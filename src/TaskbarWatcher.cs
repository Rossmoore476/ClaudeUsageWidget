using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;

namespace ClaudeUsageWidget;

/// <summary>
/// Follows what the taskbar is doing in tablet mode. Windows opens the taskbar's window to its full height at once and then slides the
/// buttons up inside it, along with your finger. The widget isn't one of them, so it has to be told how far they still have to go.
/// </summary>
internal sealed class TaskbarWatcher : IDisposable
{
    /// <summary>The slide when the buttons can't be seen at all.</summary>
    public const double Away = double.PositiveInfinity;

    private static readonly TimeSpan FirstReadTimeout = TimeSpan.FromMilliseconds(400), ReadTimeout = TimeSpan.FromSeconds(1), AwayTimeout = TimeSpan.FromSeconds(1.5);

    private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;
    private readonly WinEventProc _onMoved;
    private readonly ManualResetEvent _isOpen = new(false);
    private readonly object _lock = new();
    private nint _taskbar, _hook;
    private double? _slide;
    private DateTime _openedAt, _readAt, _awaySince;
    private double _trayBeforeOpening, _thinTray;
    private bool _isStarted;
    private volatile bool _isDisposed;

    public TaskbarWatcher() => _onMoved = OnMoved;

    /// <summary>Raised on the UI thread when the taskbar has changed shape or its buttons have moved.</summary>
    public event Action? Changed;

    public TaskbarMode Mode { get; private set; }

    /// <summary>The part of the taskbar's window that shows while it's thin, in pixels from the window's corner.</summary>
    public Rect Strip { get; private set; } = Rect.Empty;

    /// <summary>
    /// How much of a thin taskbar's end the tray icons and the clock take up, in pixels. Windows only says so for a moment, when the taskbar
    /// starts to open: the tray area's window gets the size it had while thin, and then the size it needs. Until then, this is a typical length.
    /// </summary>
    public double ThinTrayLength => _thinTray > 0 ? _thinTray : 182 * Native.TaskbarDpi / 96.0;

    /// <summary>
    /// How far down the taskbar's buttons are from where they belong, in pixels. Negative on a taskbar at the top. It's 0 outside tablet mode,
    /// and when Explorer doesn't answer in time, because a widget that doesn't slide is better than one that doesn't show.
    /// </summary>
    public double Slide
    {
        get
        {
            if (Mode != TaskbarMode.Tablet) return 0;
            lock (_lock)
            {
                var now = DateTime.UtcNow;
                if (_slide is not { } slide) return now - _openedAt < FirstReadTimeout ? Away : 0;
                if (now - _readAt > ReadTimeout) return 0;
                return slide == Away && now - _awaySince > AwayTimeout ? 0 : slide;
            }
        }
    }

    public void Update(bool follow)
    {
        var taskbar = Native.Taskbar;
        if (taskbar != _taskbar)
        {
            // Explorer has restarted, or this is the first time.
            _taskbar = taskbar;
            if (_hook != 0) UnhookWinEvent(_hook);
            var thread = GetWindowThreadProcessId(taskbar, out var process);
            _hook = thread == 0 ? 0 : SetWinEventHook(EVENT_OBJECT_LOCATIONCHANGE, EVENT_OBJECT_LOCATIONCHANGE, 0, _onMoved, process, thread, WINEVENT_OUTOFCONTEXT);
        }

        var mode = Native.GetTaskbarMode(out var strip);
        Strip = strip;
        if (mode == TaskbarMode.TabletThin) _trayBeforeOpening = TrayLength;
        if (mode == TaskbarMode.Tablet && Mode != TaskbarMode.Tablet)
        {
            lock (_lock) { _slide = null; _openedAt = DateTime.UtcNow; }
        }
        Mode = mode;
        LearnThinTray();

        if (mode != TaskbarMode.Tablet || !follow)
        {
            _isOpen.Reset();
            return;
        }
        if (!_isStarted)
        {
            _isStarted = true;
            // Explorer can take seconds to answer while it's busy, so never ask it from the UI thread.
            new Thread(Follow) { IsBackground = true, Name = "Taskbar slide" }.Start();
        }
        _isOpen.Set();
    }

    public void Dispose()
    {
        _isDisposed = true;
        _isOpen.Set();
        if (_hook != 0) UnhookWinEvent(_hook);
        _hook = 0;
    }

    private void OnMoved(nint hook, uint message, nint window, int id, int child, uint thread, uint time)
    {
        if (id != 0 || window == 0 || (window != _taskbar && window != Native.TrayArea)) return;
        // Look right away. The size only lasts a few hundredths of a second.
        LearnThinTray();
        Changed?.Invoke();
    }

    private static double TrayLength
    {
        get
        {
            Rect taskbar = Native.BoundsOf(Native.Taskbar), tray = Native.BoundsOf(Native.TrayArea);
            if (taskbar.IsEmpty || tray.IsEmpty) return 0;
            return taskbar.Height > taskbar.Width ? taskbar.Bottom - tray.Top : taskbar.Right - tray.Left;
        }
    }

    private void LearnThinTray()
    {
        if (Mode != TaskbarMode.Tablet || DateTime.UtcNow - _openedAt > TimeSpan.FromSeconds(1)) return;
        if (TrayLength is > 0 and var length && length < _trayBeforeOpening) _thinTray = length;
    }

    private void Follow()
    {
        AutomationElement? start = null;
        nint owner = 0;
        while (_isOpen.WaitOne() && !_isDisposed)
        {
            double? slide = null;
            try
            {
                var taskbar = Native.Taskbar;
                if (start is null || owner != taskbar) (start, owner) = (FindStartButton(taskbar), taskbar);
                if (start is not null) slide = SlideOf(start.Current.BoundingRectangle, Native.BoundsOf(taskbar), Native.TaskbarEdge);
            }
            catch (Exception ex) when (ex is ElementNotAvailableException or COMException or InvalidOperationException or TimeoutException or ArgumentException) { start = null; }

            bool changed;
            lock (_lock)
            {
                var now = DateTime.UtcNow;
                changed = _slide != slide;
                if (slide == Away && _slide != Away) _awaySince = now;
                (_slide, _readAt) = (slide, now);
            }
            if (changed) _dispatcher.BeginInvoke(DispatcherPriority.Render, () => Changed?.Invoke());
            Thread.Sleep(slide switch { null => 500, 0 => 50, _ => 15 });
        }
    }

    /// <summary>The Start button is as tall as the taskbar and always there. Windows cuts its bounds off at the edge of the screen.</summary>
    internal static double SlideOf(Rect start, Rect taskbar, Dock edge)
    {
        if (edge is Dock.Left or Dock.Right) return 0;
        if (start.IsEmpty || start.Width <= 0 || start.Height <= 0) return Away;
        return edge == Dock.Top ? Math.Min(0, start.Bottom - taskbar.Bottom) : Math.Max(0, start.Top - taskbar.Top);
    }

    private static AutomationElement? FindStartButton(nint taskbar)
    {
        // Only look in Explorer's own window. The widget is inside the taskbar too, and would have to answer from its UI thread.
        var content = FindWindowEx(taskbar, 0, "Windows.UI.Composition.DesktopWindowContentBridge", null);
        return content == 0 ? null : AutomationElement.FromHandle(content).FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, "StartButton"));
    }

    private const uint EVENT_OBJECT_LOCATIONCHANGE = 0x800B, WINEVENT_OUTOFCONTEXT = 0;

    private delegate void WinEventProc(nint hook, uint message, nint window, int id, int child, uint thread, uint time);

    [DllImport("user32.dll")]
    private static extern nint SetWinEventHook(uint first, uint last, nint module, WinEventProc callback, uint process, uint thread, uint flags);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnhookWinEvent(nint hook);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint window, out uint process);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint FindWindowEx(nint parent, nint after, string name, string? title);
}
