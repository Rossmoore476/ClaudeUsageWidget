using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Deskband11Lib.Wpf;
using Microsoft.Win32;

namespace ClaudeUsageWidget;

public sealed class App : Application
{
    private readonly Settings _settings = Settings.Load();
    private readonly UsageService _usage;
    private readonly FlyoutWindow _flyout;
    private readonly MenuCard _menu;
    private readonly TrayIcon _tray = new();
    private readonly TaskbarWatcher _taskbar = new();
    private readonly ThinRings _rings;
    private readonly DispatcherTimer _watch = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private DateTime _lastShowing = DateTime.UtcNow, _trayHiddenAt = DateTime.MinValue, _keepTrayUntil = DateTime.MinValue;
    private TaskbarWindow? _window;
    private bool _isRebuilding;
    private bool _hasWarned;

    [STAThread]
    public static void Main(string[] args)
    {
        using var single = new Mutex(true, "ClaudeUsageWidget.SingleInstance", out var isFirst);
        if (!isFirst) return;
        new App(args.Contains("--demo")).Run();
    }

    private App(bool demo)
    {
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        DispatcherUnhandledException += (_, e) => { Log.Write(e.Exception.ToString()); e.Handled = true; };
        _usage = new UsageService(_settings, demo);
        _flyout = new FlyoutWindow(_usage, _settings);
        _menu = new MenuCard(_usage, _settings, () => _window?.Strip.IsWideVertical != true, Refresh, Shutdown);
        _rings = new ThinRings(Fill);
        _usage.Changed += Refresh;
        _tray.Pressed += isRight => Card(isRight).NotePress();
        _tray.Clicked += isRight => ToggleCard(isRight, _tray.Bounds, Native.IsTaskbarVertical, Native.TaskbarDpi / 96.0);
        _watch.Tick += (_, _) => UpdateVisibility();
        _taskbar.Changed += UpdateVisibility;
    }

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        SystemEvents.UserPreferenceChanged += OnPreferenceChanged;
        _usage.Start();
        _watch.Start();
        await OpenAsync();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        SystemEvents.UserPreferenceChanged -= OnPreferenceChanged;
        _watch.Stop();
        _tray.Dispose();
        _taskbar.Dispose();
        _rings.Dispose();
        _window?.Close();
        base.OnExit(e);
    }

    // Raised when you switch between light and dark mode.
    private void OnPreferenceChanged(object sender, UserPreferenceChangedEventArgs e) => Dispatcher.BeginInvoke(Refresh);

    private async Task OpenAsync()
    {
        var window = new TaskbarWindow();
        _window = window;
        window.Strip.Pressed += isRight => Card(isRight).NotePress();
        window.Strip.Clicked += isRight => ToggleCard(window, isRight);
        window.Host.TaskbarWindowRecreationRequired += OnRecreationRequired;
        Refresh();

        try
        {
            await window.Host.AttachWhenLayoutReadyAsync();
            window.Show();
        }
        catch (Exception ex) { Log.Write(ex.ToString()); }

        _ = WarnIfOutsideTaskbarAsync(window);
    }

    // Explorer restarted, the monitor was unplugged, or the display scale changed. The window has to be made again.
    private async void OnRecreationRequired(object? sender, EventArgs e)
    {
        if (_isRebuilding) return;
        _isRebuilding = true;
        try
        {
            var old = _window;
            _flyout.HideCard();
            _menu.HideCard();
            old?.Host.Dispose();
            await Task.Delay(1000);
            await OpenAsync();
            if (old.IsWindowAlive()) old!.Close();
        }
        catch (Exception ex) { Log.Write(ex.ToString()); }
        finally { _isRebuilding = false; }
    }

    private async Task WarnIfOutsideTaskbarAsync(TaskbarWindow window)
    {
        await Task.Delay(TimeSpan.FromSeconds(15));
        if (_hasWarned || _settings.TrayIconOnly || window != _window || Native.IsInTaskbar(new WindowInteropHelper(window).Handle)) return;
        _hasWarned = true;
        Log.Write("The widget isn't inside the taskbar 15 seconds after it was attached.");
        MessageBox.Show($"Windows didn't let the usage widget into the taskbar. A Windows update may have changed how the taskbar works.\n\nDetails are in:\n{Log.File}", "Claude usage widget", MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    private void Refresh()
    {
        var theme = Theme.Current;
        _tray.Update(theme, _settings.TerracottaBars, _usage.Status, _usage.Snapshot);
        UpdateVisibility();
        if (_rings.Strip is { } rings) Fill(rings);
        if (_window?.Strip is { } strip) Fill(strip);
    }

    private void Fill(UsageStrip strip)
    {
        strip.Theme = Theme.Current;
        strip.Compact = _settings.Compact;
        strip.ShowBackground = _settings.ShowBackground;
        strip.Terracotta = _settings.TerracottaBars;
        strip.Status = _usage.Status;
        strip.Snapshot = _usage.Snapshot;
        strip.InvalidateVisual();
    }

    /// <summary>Hides the widget where it isn't wanted, and makes sure the tray icon is there whenever the widget isn't.</summary>
    private void UpdateVisibility()
    {
        _taskbar.Update(follow: _settings.ShowOnTabletTaskbar && !_settings.TrayIconOnly);
        var mode = _taskbar.Mode;
        var isWanted = !_settings.TrayIconOnly && (mode == TaskbarMode.Normal || _settings.ShowOnTabletTaskbar);
        var isThin = mode == TaskbarMode.TabletThin;
        if (_window is { } shown)
        {
            if (shown.Strip.IsShown != (isWanted && !isThin))
            {
                shown.Strip.IsShown = isWanted && !isThin;
                shown.Strip.InvalidateVisual();
            }
            FitToTaskbar(shown, mode);
        }
        if (isWanted && isThin)
        {
            Rect strip = _taskbar.Strip, bounds = Native.BoundsOf(Native.Taskbar);
            var isVertical = Native.IsTaskbarVertical;
            _rings.Show(strip, (isVertical ? bounds.Height : bounds.Width) - _taskbar.ThinTrayLength, isVertical, Native.TaskbarDpi / 96.0);
        }
        else _rings.Hide();

        if (isWanted && _window is { } window && !window.Strip.Pill.IsEmpty && Native.HasRoomInTaskbar(new WindowInteropHelper(window).Handle)) _lastShowing = DateTime.UtcNow;
        // The thin taskbar has no icons to click, so the widget comes back together with the rest of the taskbar. Adding an icon in between would only push things around.
        else if (mode == TaskbarMode.TabletThin && _settings.ShowOnTabletTaskbar) _lastShowing = DateTime.UtcNow;

        var now = DateTime.UtcNow;
        if (_settings.ShowTrayIcon || _settings.TrayIconOnly || (mode != TaskbarMode.Normal && !_settings.ShowOnTabletTaskbar)) _tray.Show();
        // Give the widget a moment to come up, or to find room, before the icon steps in.
        else if (now - _lastShowing > TimeSpan.FromSeconds(3))
        {
            // On a full taskbar, taking the icon away can bring back an app button that needs the widget's room. Don't go back and forth.
            if (!_tray.IsShown && now - _trayHiddenAt < TimeSpan.FromSeconds(10)) _keepTrayUntil = now + TimeSpan.FromMinutes(10);
            _tray.Show();
        }
        else if (_tray.IsShown && now - _lastShowing < TimeSpan.FromSeconds(1) && now > _keepTrayUntil)
        {
            _trayHiddenAt = now;
            _tray.Hide();
        }
    }

    /// <summary>Tells the widget where the taskbar's own parts are. That only matters in tablet mode, where they move without the widget.</summary>
    private void FitToTaskbar(TaskbarWindow window, TaskbarMode mode)
    {
        var handle = new WindowInteropHelper(window).Handle;
        window.Glides = mode == TaskbarMode.Normal;
        if (mode == TaskbarMode.Normal || handle == 0)
        {
            window.Strip.SetTaskbar(TaskbarMode.Normal, 0, 0, double.PositiveInfinity);
            return;
        }

        var scale = VisualTreeHelper.GetDpi(window.Strip).DpiScaleX;
        Rect bounds = Native.BoundsOf(handle), tray = Native.BoundsOf(Native.TrayArea);
        var isVertical = window.Strip.IsVertical;
        var limit = bounds.IsEmpty || tray.IsEmpty ? double.PositiveInfinity : isVertical ? tray.Top - bounds.Top : tray.Left - bounds.Left;
        window.Strip.SetTaskbar(mode, _taskbar.Slide / scale, 0, limit / scale);
    }

    private CardWindow Card(bool isRight) => isRight ? _menu : _flyout;

    private void ToggleCard(TaskbarWindow window, bool isRight)
    {
        var pill = window.Strip.Pill;
        if (pill.IsEmpty) return;
        var anchor = new Rect(window.Strip.PointToScreen(pill.TopLeft), window.Strip.PointToScreen(pill.BottomRight));
        ToggleCard(isRight, anchor, window.Strip.IsVertical, VisualTreeHelper.GetDpi(window.Strip).DpiScaleX);
    }

    private void ToggleCard(bool isRight, Rect anchor, bool isTaskbarVertical, double scale)
    {
        var opened = Card(isRight).Toggle(anchor, isTaskbarVertical, scale);
        if (opened && !isRight) _usage.RefreshIfOlderThan(TimeSpan.FromMinutes(1));
    }
}
