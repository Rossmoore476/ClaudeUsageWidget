using System.Globalization;
using System.Text.RegularExpressions;

namespace ClaudeUsageWidget;

/// <summary>
/// Reads the text that `claude -p /usage` prints, for example:
///   Current session: 23% used · resets Oct 9 at 2am (America/Chicago)
///   Current week (all models): 41% used · resets Oct 12, 11:30pm (America/Chicago)
///   Current week (Fable): 8% used · resets Oct 12 at 11pm (America/Chicago)
/// This is text for people, not a stable format. If a Claude Code update changes it, fix it here.
/// </summary>
public static partial class UsageParser
{
    [GeneratedRegex(@"^\s*Current (?<kind>session|week)(?:\s*\((?<model>[^)]+)\))?:\s*(?<pct>\d+(?:\.\d+)?)%(?<rest>.*)$", RegexOptions.Multiline | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex LimitLine();

    [GeneratedRegex(@"resets\s+(?:(?<mon>[A-Za-z]{3,9})\s+(?<day>\d{1,2})(?:,\s*(?<year>\d{4}))?(?:\s*,\s*|\s+at\s+|\s+))?(?<hour>\d{1,2})(?::(?<min>\d{2}))?\s*(?<ampm>[ap]m)?(?:\s*\((?<tz>[^)]+)\))?", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ResetTime();

    [GeneratedRegex(@"\x1B\[[0-?]*[ -/]*[@-~]")]
    private static partial Regex AnsiCodes();

    public static IReadOnlyList<UsageLimit> Parse(string text, DateTimeOffset now)
    {
        var limits = new List<UsageLimit>();
        foreach (Match m in LimitLine().Matches(AnsiCodes().Replace(text, "").Replace("\r", "")))
        {
            var isSession = m.Groups["kind"].Value.Equals("session", StringComparison.OrdinalIgnoreCase);
            var model = m.Groups["model"].Success ? m.Groups["model"].Value.Trim() : null;
            var percent = double.Parse(m.Groups["pct"].Value, CultureInfo.InvariantCulture);
            limits.Add(new UsageLimit(isSession, model, Math.Clamp(percent, 0, 100), ParseReset(m.Groups["rest"].Value, now)));
        }
        return limits;
    }

    internal static DateTimeOffset? ParseReset(string text, DateTimeOffset now)
    {
        var m = ResetTime().Match(text);
        if (!m.Success) return null;

        var hour = int.Parse(m.Groups["hour"].Value, CultureInfo.InvariantCulture);
        var minute = m.Groups["min"].Success ? int.Parse(m.Groups["min"].Value, CultureInfo.InvariantCulture) : 0;
        if (m.Groups["ampm"].Success)
        {
            if (hour is < 1 or > 12) return null;
            hour = hour % 12 + (m.Groups["ampm"].Value.StartsWith("p", StringComparison.OrdinalIgnoreCase) ? 12 : 0);
        }
        if (hour > 23 || minute > 59) return null;

        var zone = FindZone(m.Groups["tz"].Value);
        var localNow = TimeZoneInfo.ConvertTime(now, zone);

        if (!m.Groups["mon"].Success)
        {
            // Time only: the next time the clock shows it.
            var today = localNow.Date.AddHours(hour).AddMinutes(minute);
            var at = InZone(today, zone);
            return at > now ? at : InZone(today.AddDays(1), zone);
        }

        if (!DateTime.TryParseExact(m.Groups["mon"].Value[..3], "MMM", CultureInfo.InvariantCulture, DateTimeStyles.None, out var month)) return null;
        var day = int.Parse(m.Groups["day"].Value, CultureInfo.InvariantCulture);

        // The year is normally left out, so take the one that lands closest to now. This matters around New Year.
        var years = m.Groups["year"].Success
            ? [int.Parse(m.Groups["year"].Value, CultureInfo.InvariantCulture)]
            : new[] { localNow.Year - 1, localNow.Year, localNow.Year + 1 };
        return years
            .Where(y => y is > 0 and < 9999 && day >= 1 && day <= DateTime.DaysInMonth(y, month.Month))
            .Select(y => (DateTimeOffset?)InZone(new DateTime(y, month.Month, day, hour, minute, 0), zone))
            .MinBy(d => Math.Abs((d!.Value - now).Ticks));
    }

    private static DateTimeOffset InZone(DateTime wallClock, TimeZoneInfo zone)
    {
        wallClock = DateTime.SpecifyKind(wallClock, DateTimeKind.Unspecified);
        if (zone.IsInvalidTime(wallClock)) wallClock = wallClock.AddHours(1);
        return new DateTimeOffset(wallClock, zone.GetUtcOffset(wallClock));
    }

    private static TimeZoneInfo FindZone(string id) =>
        id.Length > 0 && TimeZoneInfo.TryFindSystemTimeZoneById(id.Trim(), out var zone) ? zone : TimeZoneInfo.Local;
}
