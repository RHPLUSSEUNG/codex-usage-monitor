using System.Drawing;
using System.Drawing.Imaging;
using CodexUsageMonitor.Models;
using CodexUsageMonitor.Services;
using CodexUsageMonitor.UI;

namespace CodexUsageMonitor.Tests;

public sealed class AntigravityTests
{
    private const string SampleAgyJson = """
        {
          "status": "SUCCESS",
          "command": {
            "name": "usage",
            "data": {
              "groups": [
                {
                  "name": "Gemini Models",
                  "buckets": [
                    {
                      "id": "gemini-weekly",
                      "window": "weekly",
                      "remaining_fraction": 0.90,
                      "reset_time": "2026-12-08T10:46:54Z"
                    },
                    {
                      "id": "gemini-5h",
                      "window": "5h",
                      "remaining_fraction": 0.87,
                      "reset_time": "2026-12-04T07:48:02Z"
                    }
                  ]
                },
                {
                  "name": "Claude and GPT models",
                  "buckets": [
                    {
                      "id": "3p-weekly",
                      "window": "weekly",
                      "remaining_fraction": 0.91,
                      "reset_time": "2026-12-09T01:24:25Z"
                    },
                    {
                      "id": "3p-5h",
                      "window": "5h",
                      "remaining_fraction": 1.0,
                      "reset_time": "1970-01-01T00:00:00Z"
                    }
                  ]
                }
              ]
            }
          }
        }
        """;

    [Fact]
    public void ParseOutput_extracts_gemini_and_claude_quotas_and_treats_epoch_zero_as_null_reset()
    {
        AntigravityUsageSnapshot snapshot = AntigravityUsageClient.ParseOutput(SampleAgyJson);

        Assert.Null(snapshot.Error);
        Assert.True(snapshot.HasAnyQuota);
        Assert.NotNull(snapshot.GeminiFiveHour);
        Assert.NotNull(snapshot.GeminiWeekly);
        Assert.NotNull(snapshot.ClaudeFiveHour);
        Assert.NotNull(snapshot.ClaudeWeekly);

        Assert.Equal(87, Math.Round(snapshot.GeminiFiveHour!.RemainingPercent));
        Assert.Equal(90, Math.Round(snapshot.GeminiWeekly!.RemainingPercent));
        Assert.Equal(100, Math.Round(snapshot.ClaudeFiveHour!.RemainingPercent));
        Assert.Equal(91, Math.Round(snapshot.ClaudeWeekly!.RemainingPercent));

        Assert.NotNull(snapshot.GeminiFiveHour.ResetsAt);
        Assert.NotNull(snapshot.GeminiWeekly.ResetsAt);
        Assert.Null(snapshot.ClaudeFiveHour.ResetsAt);
        Assert.NotNull(snapshot.ClaudeWeekly.ResetsAt);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not json at all")]
    [InlineData("""{"status":"ERROR","response":"Not signed in"}""")]
    public void ParseOutput_reports_errors_cleanly_on_invalid_or_failed_output(string output)
    {
        AntigravityUsageSnapshot snapshot = AntigravityUsageClient.ParseOutput(output);

        Assert.False(snapshot.HasAnyQuota);
        Assert.False(string.IsNullOrWhiteSpace(snapshot.Error));
    }

    [Fact]
    public void Antigravity_settings_and_presets_round_trip_without_affecting_defaults()
    {
        var defaults = new AppSettings();
        Assert.False(defaults.EnableAntigravity);
        Assert.True(defaults.ShowProviderIcons);
        Assert.Equal(ResetTimeDisplayMode.All, defaults.ResetTimeDisplayMode);
        Assert.Equal("agy", defaults.AgyExecutable);

        using var directory = new TemporaryDirectory();
        var settings = new AppSettings
        {
            EnableAntigravity = true,
            AgyExecutable = @"C:\Tools\agy.exe",
            ShowProviderIcons = false,
            ResetTimeDisplayMode = ResetTimeDisplayMode.AntigravityOnly
        };
        settings.Preset2 = CompactBarPreset.Capture(settings);
        SettingsStore.SaveToDirectory(settings, directory.Path);

        AppSettings loaded = SettingsStore.LoadFromDirectory(directory.Path).Settings;
        Assert.True(loaded.EnableAntigravity);
        Assert.Equal(@"C:\Tools\agy.exe", loaded.AgyExecutable);
        Assert.False(loaded.ShowProviderIcons);
        Assert.Equal(ResetTimeDisplayMode.AntigravityOnly, loaded.ResetTimeDisplayMode);

        var restored = new AppSettings();
        loaded.Preset2!.ApplyTo(restored);
        Assert.True(restored.EnableAntigravity);
        Assert.False(restored.ShowProviderIcons);
        Assert.Equal(ResetTimeDisplayMode.AntigravityOnly, restored.ResetTimeDisplayMode);
    }

    [Fact]
    public void Antigravity_compact_bar_renders_all_reset_modes_and_shrinks_when_hidden()
    {
        var now = DateTimeOffset.UtcNow;
        var agy = new AntigravityUsageSnapshot(
            new QuotaWindow(13, 300, now.AddHours(2)),
            new QuotaWindow(10, 10080, now.AddDays(4)),
            new QuotaWindow(0, 300, null),
            new QuotaWindow(9, 10080, now.AddDays(5)),
            now);
        var snapshot = new UsageSnapshot(
            new QuotaWindow(15, 300, now.AddHours(3)),
            new QuotaWindow(26, 10080, now.AddDays(4)),
            null, null, now, null, null, null, agy);

        var settings = new AppSettings { EnableAntigravity = true };
        settings.Cpu.Enabled = false;
        settings.Memory.Enabled = false;

        settings.ResetTimeDisplayMode = ResetTimeDisplayMode.All;
        Size allSize = CompactBarRenderer.CalculateSize(settings, 1f, 48);

        settings.ResetTimeDisplayMode = ResetTimeDisplayMode.None;
        Size noneSize = CompactBarRenderer.CalculateSize(settings, 1f, 48);

        Assert.True(noneSize.Width < allSize.Width);
        Assert.Equal(allSize.Height, noneSize.Height);

        foreach (ResetTimeDisplayMode mode in Enum.GetValues<ResetTimeDisplayMode>())
        foreach (bool showIcons in new[] { true, false })
        foreach (ThemeVariant theme in new[] { ThemeVariant.Dark, ThemeVariant.Light })
        {
            settings.ResetTimeDisplayMode = mode;
            settings.ShowProviderIcons = showIcons;
            settings.ThemeVariant = theme;
            settings.FollowSystemTheme = false;

            Size size = CompactBarRenderer.CalculateSize(settings, 1.5f, 72);
            using var bitmap = new Bitmap(size.Width, size.Height, PixelFormat.Format32bppArgb);
            bitmap.SetResolution(144, 144);
            using var graphics = Graphics.FromImage(bitmap);
            var hits = new List<CompactBarRenderer.HitRegion>();
            CompactBarRenderer.DrawWithRegions(graphics, size, settings, snapshot, SystemUsageSnapshot.Empty, 1.5f, hits, themeResolved: true);

            Assert.All(hits, hit => Assert.True(new Rectangle(Point.Empty, size).Contains(hit.Bounds)));
        }
    }

    [Fact]
    public void Tooltip_and_reset_gate_include_antigravity_when_present()
    {
        var now = DateTimeOffset.UtcNow;
        var agy = new AntigravityUsageSnapshot(
            new QuotaWindow(13, 300, now.AddMinutes(-1)),
            new QuotaWindow(10, 10080, now.AddDays(4)),
            new QuotaWindow(0, 300, null),
            new QuotaWindow(9, 10080, now.AddDays(5)),
            now);
        var snapshot = new UsageSnapshot(
            new QuotaWindow(15, 300, now.AddHours(3)),
            new QuotaWindow(26, 10080, now.AddDays(4)),
            null, null, now, null, null, null, agy);

        string tooltip = CompactBarRenderer.FormatResetTooltip(snapshot, AppLanguage.English);
        Assert.Contains("Gemini", tooltip);
        Assert.Contains("Claude", tooltip);

        var gate = new ResetRefreshGate();
        Assert.True(gate.ShouldRefresh(snapshot, now, 100_000, refreshInProgress: false));
    }
}
