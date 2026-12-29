using System.Globalization;

namespace ClaudeUsageWidget;

/// <summary>One limit from Claude Code's /usage, such as the 5-hour session or a weekly cap.</summary>
public sealed record UsageLimit(bool IsSession, string? Model, double Percent, DateTimeOffset? ResetsAt)
{
    private bool IsAllModels => Model is null || Model.Equals("all models", StringComparison.OrdinalIgnoreCase);

    public string ShortLabel => IsSession ? "Session" : IsAllModels ? "Week" : Model!;

    public string LongLabel => IsSession ? "Current session" : IsAllModels ? "Weekly · All models" : $"Weekly · {Model}";

    /// <summary>For the taskbar: "45m", "3h" or "Sat".</summary>
    public string ShortReset(DateTimeOffset now)
    {
        if (ResetsAt is not { } at) return "–";
        var left = at - now;
        if (left <= TimeSpan.Zero) return "now";
        if (left < TimeSpan.FromHours(1)) return $"{Math.Max(1, (int)left.TotalMinutes)}m";
        if (left < TimeSpan.FromHours(24)) return $"{(int)left.TotalHours}h";
        return at.ToLocalTime().ToString("ddd", CultureInfo.InvariantCulture);
    }

    /// <summary>For the flyout: "Resets in 3h" or "Resets Saturday".</summary>
    public string LongReset(DateTimeOffset now)
    {
        if (ResetsAt is not { } at) return "Not started";
        var left = at - now;
        if (left <= TimeSpan.Zero) return "Resetting";
        if (left < TimeSpan.FromHours(24)) return $"Resets in {ShortReset(now)}";
        return $"Resets {at.ToLocalTime().ToString("dddd", CultureInfo.InvariantCulture)}";
    }
}

public sealed record UsageSnapshot(IReadOnlyList<UsageLimit> Limits, DateTimeOffset FetchedAt)
{
    /// <summary>The two limits that fit in the taskbar. Some accounts have no session limit; they show two weekly ones.</summary>
    public IReadOnlyList<UsageLimit> TopTwo => Limits.Take(2).ToList();

    public bool HasPassedReset(DateTimeOffset now) => Limits.Any(l => l.ResetsAt is { } at && at > FetchedAt && at <= now);
}

public enum UsageStatus { Loading, Ok, Stale, NotInstalled, NoPlanLimits, Failed }

public sealed record FetchResult(UsageStatus Status, UsageSnapshot? Snapshot = null, string? Error = null);
