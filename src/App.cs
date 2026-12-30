using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Deskband11Lib.Wpf;
using Microsoft.Win32;

namespace ClaudeUsageWidget;

public sealed class App : Application
{
    private readonly Settings _settings = Settings.Load();
    private readonly UsageService _usage;
    private readonly FlyoutWindow _flyout;
    private readonly MenuCard _menu;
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
        _usage.Changed += Refresh;
    }

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        SystemEvents.UserPreferenceChanged += OnPreferenceChanged;
        _usage.Start();
        await OpenAsync();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        SystemEvents.UserPreferenceChanged -= OnPreferenceChanged;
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
        if (_hasWarned || window != _window || Native.IsInTaskbar(new WindowInteropHelper(window).Handle)) return;
        _hasWarned = true;
        Log.Write("The widget isn't inside the taskbar 15 seconds after it was attached.");
        MessageBox.Show($"Windows didn't let the usage widget into the taskbar. A Windows update may have changed how the taskbar works.\n\nDetails are in:\n{Log.File}", "Claude usage widget", MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    private void Refresh()
    {
        if (_window?.Strip is not { } strip) return;
        strip.Theme = Theme.Current;
        strip.Compact = _settings.Compact;
        strip.ShowBackground = _settings.ShowBackground;
        strip.Terracotta = _settings.TerracottaBars;
        strip.Status = _usage.Status;
        strip.Snapshot = _usage.Snapshot;
        strip.InvalidateVisual();
    }

    private CardWindow Card(bool isRight) => isRight ? _menu : _flyout;

    private void ToggleCard(TaskbarWindow window, bool isRight)
    {
        var pill = window.Strip.Pill;
        if (pill.IsEmpty) return;
        var anchor = new Rect(window.Strip.PointToScreen(pill.TopLeft), window.Strip.PointToScreen(pill.BottomRight));
        var opened = Card(isRight).Toggle(anchor, window.Strip.IsVertical, VisualTreeHelper.GetDpi(window.Strip).DpiScaleX);
        if (opened && !isRight) _usage.RefreshIfOlderThan(TimeSpan.FromMinutes(1));
    }
}
