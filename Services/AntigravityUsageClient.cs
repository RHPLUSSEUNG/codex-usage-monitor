using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using CodexUsageMonitor.Models;

namespace CodexUsageMonitor.Services;

public sealed class AntigravityUsageClient
{
    private static readonly Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
    private readonly string _executable;

    public AntigravityUsageClient(string? executable = null)
    {
        _executable = string.IsNullOrWhiteSpace(executable) ? "agy" : executable.Trim();
    }

    public async Task<AntigravityUsageSnapshot> GetUsageAsync(CancellationToken cancellationToken)
    {
        try
        {
            string resolvedPath = ResolveExecutable(_executable);
            ProcessStartInfo startInfo = CreateStartInfo(resolvedPath);

            using var process = new Process { StartInfo = startInfo };
            if (!process.Start())
                return new AntigravityUsageSnapshot(null, null, null, null, DateTimeOffset.Now, "Failed to start agy CLI.");

            Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync(cancellationToken);
            Task<string> stderrTask = process.StandardError.ReadToEndAsync(cancellationToken);

            try
            {
                await process.WaitForExitAsync(cancellationToken);
            }
            catch (OperationCanceledException)
            {
                TryKill(process);
                throw;
            }

            string stdout = await stdoutTask;
            string stderr = await stderrTask;

            if (process.ExitCode != 0)
            {
                string detail = !string.IsNullOrWhiteSpace(stderr)
                    ? stderr.Trim()
                    : $"agy CLI exited with code {process.ExitCode}.";
                return new AntigravityUsageSnapshot(null, null, null, null, DateTimeOffset.Now, detail);
            }

            return ParseOutput(stdout);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new AntigravityUsageSnapshot(null, null, null, null, DateTimeOffset.Now, "Antigravity usage query timed out.");
        }
        catch (Exception exception)
        {
            AppLog.Warning($"Antigravity usage query failed ({exception.GetType().Name}): {exception.Message}");
            return new AntigravityUsageSnapshot(null, null, null, null, DateTimeOffset.Now, exception.Message);
        }
    }

    internal static AntigravityUsageSnapshot ParseOutput(string stdout)
    {
        if (string.IsNullOrWhiteSpace(stdout))
            return new AntigravityUsageSnapshot(null, null, null, null, DateTimeOffset.Now, "Empty output from agy CLI.");

        int jsonStart = stdout.IndexOf('{');
        int jsonEnd = stdout.LastIndexOf('}');
        if (jsonStart < 0 || jsonEnd <= jsonStart)
            return new AntigravityUsageSnapshot(null, null, null, null, DateTimeOffset.Now, "Invalid JSON output from agy CLI.");

        string json = stdout[jsonStart..(jsonEnd + 1)];
        using JsonDocument document = JsonDocument.Parse(json);
        JsonElement root = document.RootElement;

        if (root.TryGetProperty("status", out JsonElement statusElement)
            && !string.Equals(statusElement.GetString(), "SUCCESS", StringComparison.OrdinalIgnoreCase))
        {
            string message = root.TryGetProperty("response", out JsonElement responseElement)
                             && !string.IsNullOrWhiteSpace(responseElement.GetString())
                ? responseElement.GetString()!
                : "Antigravity usage query returned a non-success status.";
            return new AntigravityUsageSnapshot(null, null, null, null, DateTimeOffset.Now, message);
        }

        QuotaWindow? gemini5h = null;
        QuotaWindow? geminiWeekly = null;
        QuotaWindow? claude5h = null;
        QuotaWindow? claudeWeekly = null;

        if (root.TryGetProperty("command", out JsonElement command)
            && command.TryGetProperty("data", out JsonElement data)
            && data.TryGetProperty("groups", out JsonElement groups)
            && groups.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement group in groups.EnumerateArray())
            {
                string groupName = group.TryGetProperty("name", out JsonElement nameElement)
                    ? nameElement.GetString() ?? ""
                    : "";

                if (!group.TryGetProperty("buckets", out JsonElement buckets)
                    || buckets.ValueKind != JsonValueKind.Array)
                {
                    continue;
                }

                foreach (JsonElement bucket in buckets.EnumerateArray())
                {
                    string id = bucket.TryGetProperty("id", out JsonElement idEl)
                        ? idEl.GetString() ?? ""
                        : "";
                    string window = bucket.TryGetProperty("window", out JsonElement winEl)
                        ? winEl.GetString() ?? ""
                        : "";

                    if (!bucket.TryGetProperty("remaining_fraction", out JsonElement fracEl)
                        || fracEl.ValueKind != JsonValueKind.Number
                        || !fracEl.TryGetDouble(out double remainingFraction))
                    {
                        continue;
                    }

                    bool isWeekly = string.Equals(window, "weekly", StringComparison.OrdinalIgnoreCase)
                                    || id.EndsWith("-weekly", StringComparison.OrdinalIgnoreCase);
                    bool isFiveHour = string.Equals(window, "5h", StringComparison.OrdinalIgnoreCase)
                                      || id.EndsWith("-5h", StringComparison.OrdinalIgnoreCase);
                    if (!isWeekly && !isFiveHour)
                        continue;

                    DateTimeOffset? resetsAt = ParseResetTime(bucket);
                    double remainingPercent = Math.Clamp(remainingFraction * 100d, 0d, 100d);
                    double usedPercent = Math.Clamp(100d - remainingPercent, 0d, 100d);
                    int durationMinutes = isWeekly ? 7 * 24 * 60 : 5 * 60;
                    var quotaWindow = new QuotaWindow(usedPercent, durationMinutes, resetsAt);

                    bool isGemini = id.StartsWith("gemini", StringComparison.OrdinalIgnoreCase)
                                    || groupName.Contains("gemini", StringComparison.OrdinalIgnoreCase);
                    bool isClaude = id.StartsWith("3p", StringComparison.OrdinalIgnoreCase)
                                    || id.StartsWith("claude", StringComparison.OrdinalIgnoreCase)
                                    || groupName.Contains("claude", StringComparison.OrdinalIgnoreCase);

                    if (isGemini)
                    {
                        if (isFiveHour) gemini5h = quotaWindow;
                        else if (isWeekly) geminiWeekly = quotaWindow;
                    }
                    else if (isClaude)
                    {
                        if (isFiveHour) claude5h = quotaWindow;
                        else if (isWeekly) claudeWeekly = quotaWindow;
                    }
                }
            }
        }

        string? error = gemini5h is null && geminiWeekly is null && claude5h is null && claudeWeekly is null
            ? "No Gemini or Claude quota buckets found in agy output."
            : null;

        return new AntigravityUsageSnapshot(
            gemini5h,
            geminiWeekly,
            claude5h,
            claudeWeekly,
            DateTimeOffset.Now,
            error);
    }

    private static DateTimeOffset? ParseResetTime(JsonElement bucket)
    {
        if (!bucket.TryGetProperty("reset_time", out JsonElement resetEl)
            || resetEl.ValueKind != JsonValueKind.String)
        {
            return null;
        }

        string? raw = resetEl.GetString();
        if (string.IsNullOrWhiteSpace(raw))
            return null;

        if (!DateTimeOffset.TryParse(
                raw,
                CultureInfo.InvariantCulture,
                DateTimeStyles.RoundtripKind,
                out DateTimeOffset parsed))
        {
            return null;
        }

        return parsed.UtcDateTime.Year <= 1970 ? null : parsed.ToLocalTime();
    }

    internal static string ResolveExecutable(string configured)
    {
        string trimmed = string.IsNullOrWhiteSpace(configured) ? "agy" : configured.Trim();
        if (Path.IsPathRooted(trimmed) && File.Exists(trimmed))
            return trimmed;

        string? pathEnv = Environment.GetEnvironmentVariable("PATH");
        if (!string.IsNullOrWhiteSpace(pathEnv))
        {
            string[] candidates = trimmed.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
                                  || trimmed.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase)
                ? [trimmed]
                : [trimmed + ".exe", trimmed + ".cmd", trimmed];

            foreach (string dir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            {
                string cleanDir = dir.Trim().Trim('"');
                if (string.IsNullOrWhiteSpace(cleanDir))
                    continue;
                foreach (string candidate in candidates)
                {
                    try
                    {
                        string full = Path.Combine(cleanDir, candidate);
                        if (File.Exists(full))
                            return full;
                    }
                    catch
                    {
                        // Ignore malformed PATH entries.
                    }
                }
            }
        }

        string defaultLocalPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "agy",
            "bin",
            "agy.exe");
        if (File.Exists(defaultLocalPath))
            return defaultLocalPath;

        return trimmed;
    }

    private static ProcessStartInfo CreateStartInfo(string executablePath)
    {
        var startInfo = new ProcessStartInfo
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Utf8NoBom,
            StandardErrorEncoding = Utf8NoBom
        };

        if (executablePath.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase)
            || executablePath.EndsWith(".bat", StringComparison.OrdinalIgnoreCase))
        {
            startInfo.FileName = Environment.GetEnvironmentVariable("ComSpec") ?? "cmd.exe";
            startInfo.ArgumentList.Add("/d");
            startInfo.ArgumentList.Add("/c");
            startInfo.ArgumentList.Add(executablePath);
        }
        else
        {
            startInfo.FileName = executablePath;
        }

        startInfo.ArgumentList.Add("-p");
        startInfo.ArgumentList.Add("/usage");
        startInfo.ArgumentList.Add("--output-format");
        startInfo.ArgumentList.Add("json");
        return startInfo;
    }

    private static void TryKill(Process process)
    {
        try
        {
            if (!process.HasExited)
                process.Kill(entireProcessTree: true);
        }
        catch
        {
            // Best-effort cleanup.
        }
    }
}
