namespace CodexUsageMonitor.Models;

public sealed record QuotaWindow(double UsedPercent, int WindowDurationMinutes, DateTimeOffset? ResetsAt)
{
    public double RemainingPercent => Math.Clamp(100d - UsedPercent, 0d, 100d);
}

public sealed record AntigravityUsageSnapshot(
    QuotaWindow? GeminiFiveHour,
    QuotaWindow? GeminiWeekly,
    QuotaWindow? ClaudeFiveHour,
    QuotaWindow? ClaudeWeekly,
    DateTimeOffset UpdatedAt,
    string? Error = null)
{
    public static AntigravityUsageSnapshot Empty { get; } =
        new(null, null, null, null, DateTimeOffset.MinValue);

    public bool HasAnyQuota =>
        GeminiFiveHour is not null
        || GeminiWeekly is not null
        || ClaudeFiveHour is not null
        || ClaudeWeekly is not null;
}

public sealed record UsageSnapshot(
    QuotaWindow? FiveHour,
    QuotaWindow? Weekly,
    long? TodayTokens,
    long? LifetimeTokens,
    DateTimeOffset UpdatedAt,
    string? Error = null,
    DateOnly? LastTokenUsageDate = null,
    string? TokenUsageStatus = null,
    AntigravityUsageSnapshot? Antigravity = null)
{
    public static UsageSnapshot Waiting { get; } =
        new(null, null, null, null, DateTimeOffset.MinValue, "사용량을 불러오는 중");
}
