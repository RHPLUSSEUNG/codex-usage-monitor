using CodexUsageMonitor.Models;

namespace CodexUsageMonitor.Services;

internal sealed class ResetRefreshGate
{
    private static readonly TimeSpan MinimumRetryInterval = TimeSpan.FromMinutes(1);
    private long? _lastAttemptTick;

    public void RecordRefreshAttempt(long monotonicMilliseconds) =>
        _lastAttemptTick = monotonicMilliseconds;

    public bool ShouldRefresh(
        UsageSnapshot snapshot,
        DateTimeOffset now,
        long monotonicMilliseconds,
        bool refreshInProgress)
    {
        if (refreshInProgress || !string.IsNullOrWhiteSpace(snapshot.Error))
            return false;

        bool resetReached = (snapshot.FiveHour?.ResetsAt is { } fiveHour && fiveHour <= now)
                            || (snapshot.Weekly?.ResetsAt is { } weekly && weekly <= now)
                            || (snapshot.Antigravity?.GeminiFiveHour?.ResetsAt is { } gem5h && gem5h <= now)
                            || (snapshot.Antigravity?.GeminiWeekly?.ResetsAt is { } gemWk && gemWk <= now)
                            || (snapshot.Antigravity?.ClaudeFiveHour?.ResetsAt is { } claude5h && claude5h <= now)
                            || (snapshot.Antigravity?.ClaudeWeekly?.ResetsAt is { } claudeWk && claudeWk <= now);
        if (!resetReached)
            return false;

        if (_lastAttemptTick is { } last
            && monotonicMilliseconds >= last
            && monotonicMilliseconds - last < MinimumRetryInterval.TotalMilliseconds)
            return false;

        RecordRefreshAttempt(monotonicMilliseconds);
        return true;
    }
}
