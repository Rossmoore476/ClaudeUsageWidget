using System.Windows.Threading;

namespace ClaudeUsageWidget;

/// <summary>Keeps the numbers fresh and tells the UI when anything on screen should change.</summary>
public sealed class UsageService
{
    private static readonly TimeSpan StaleAfter = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan MinimumRetry = TimeSpan.FromMinutes(1);

    private readonly Settings _settings;
    private readonly bool _demo;
    private readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromSeconds(20) };
    private DateTimeOffset _lastAttempt = DateTimeOffset.MinValue;
    private FetchResult _last = new(UsageStatus.Loading);

    public UsageService(Settings settings, bool demo)
    {
        _settings = settings;
        _demo = demo;
        _tick.Tick += (_, _) => { RefreshIfDue(); Changed?.Invoke(); };
    }

    public event Action? Changed;

    public UsageSnapshot? Snapshot { get; private set; }
    public bool IsRefreshing { get; private set; }
    public string? Error => _last.Error;
    public bool LastCheckFailed => _last.Status is not (UsageStatus.Ok or UsageStatus.Loading);

    /// <summary>What to show. Recent numbers stay up through a failed check; old ones are grayed out.</summary>
    public UsageStatus Status
    {
        get
        {
            if (Snapshot is { } s && DateTimeOffset.Now - s.FetchedAt < StaleAfter) return UsageStatus.Ok;
            if (_last.Status is UsageStatus.NotInstalled or UsageStatus.NoPlanLimits) return _last.Status;
            return Snapshot is not null ? UsageStatus.Stale : _last.Status;
        }
    }

    public void Start()
    {
        _tick.Start();
        _ = RefreshAsync();
    }

    public void RefreshIfOlderThan(TimeSpan age)
    {
        if (DateTimeOffset.Now - _lastAttempt > age) _ = RefreshAsync();
    }

    public async Task RefreshAsync()
    {
        if (IsRefreshing) return;
        IsRefreshing = true;
        _lastAttempt = DateTimeOffset.Now;
        Changed?.Invoke();
        try
        {
            _last = _demo ? await DemoAsync() : await Task.Run(() => ClaudeCode.FetchAsync(_settings.ClaudePath));
            if (_last.Snapshot is not null) Snapshot = _last.Snapshot;
        }
        finally
        {
            IsRefreshing = false;
            Changed?.Invoke();
        }
    }

    private void RefreshIfDue()
    {
        var now = DateTimeOffset.Now;
        var sinceAttempt = now - _lastAttempt;
        var interval = TimeSpan.FromMinutes(Math.Clamp(_settings.RefreshMinutes, 1, 60));
        // Also check soon after a limit resets, so the bar drops back without waiting for the next round.
        var justReset = Snapshot?.HasPassedReset(now) == true && sinceAttempt >= MinimumRetry;
        if (sinceAttempt >= interval || sinceAttempt < TimeSpan.Zero || justReset) _ = RefreshAsync();
    }

    private static async Task<FetchResult> DemoAsync()
    {
        await Task.Delay(600);
        var now = DateTimeOffset.Now;
        return new FetchResult(UsageStatus.Ok, new UsageSnapshot(
        [
            new UsageLimit(true, null, 24, now.AddHours(3.5)),
            new UsageLimit(false, "all models", 61, now.AddDays(4)),
            new UsageLimit(false, "Fable", 12, now.AddDays(4)),
        ], now));
    }
}
