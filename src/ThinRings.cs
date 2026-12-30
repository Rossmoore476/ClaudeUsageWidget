using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace ClaudeUsageWidget;

/// <summary>
/// The two small rings on a thin taskbar. They have a window of their own, because Deskband11Lib keeps the widget's window next to the
/// tray icons of the open taskbar. The thin one shows fewer icons, which start further along.
/// </summary>
/// <param name="fill">Gives a new strip its numbers and colors.</param>
internal sealed class ThinRings(Action<UsageStrip> fill) : IDisposable
{
    /// <summary>Space around the rings, so their edges aren't cut off.</summary>
    private const double Padding = 1;

    private HwndSource? _source;
    private nint _taskbar;
    private Int32Rect _place;

    /// <summary>The part that draws the rings. Null until they have been shown.</summary>
    public UsageStrip? Strip { get; private set; }

    /// <param name="strip">What shows of the taskbar, in pixels from the corner of its window.</param>
    /// <param name="end">Where the tray icons start, along the taskbar.</param>
    public void Show(Rect strip, double end, bool isVertical, double scale)
    {
        var taskbar = Native.Taskbar;
        // The window goes down with Explorer.
        if (_source is null || _source.IsDisposed || _taskbar != taskbar)
        {
            Dispose();
            Strip = new UsageStrip();
            fill(Strip);
            _taskbar = taskbar;
            _source = new HwndSource(new HwndSourceParameters("Claude usage rings", 1, 1)
            {
                ParentWindow = taskbar, WindowStyle = WS_CHILD, ExtendedWindowStyle = WS_EX_TRANSPARENT | WS_EX_NOACTIVATE, UsesPerPixelTransparency = true,
            }) { RootVisual = Strip };
        }

        Strip!.IsVertical = isVertical;
        var length = (int)Math.Ceiling((Strip.ThinLength + Padding * 2) * scale);
        var start = (int)Math.Round(end + Padding * scale) - length;
        var place = isVertical ? new Int32Rect((int)strip.X, start, (int)strip.Width, length) : new Int32Rect(start, (int)strip.Y, length, (int)strip.Height);
        Strip.SetTaskbar(TaskbarMode.TabletThin, 0, (isVertical ? place.Width : place.Height) / scale / 2, double.PositiveInfinity);

        if (place == _place && GetWindow(taskbar, GW_CHILD) == _source.Handle) return;
        _place = place;
        SetWindowPos(_source.Handle, HWND_TOP, place.X, place.Y, place.Width, place.Height, SWP_NOACTIVATE | SWP_SHOWWINDOW);
    }

    public void Hide()
    {
        if (_place.IsEmpty) return;
        _place = Int32Rect.Empty;
        if (_source is { IsDisposed: false }) ShowWindow(_source.Handle, SW_HIDE);
    }

    public void Dispose()
    {
        _source?.Dispose();
        _source = null;
        Strip = null;
        _place = Int32Rect.Empty;
    }

    private const int WS_CHILD = 0x40000000, WS_EX_TRANSPARENT = 0x20, WS_EX_NOACTIVATE = 0x08000000, SW_HIDE = 0;
    private const uint GW_CHILD = 5, SWP_NOACTIVATE = 0x10, SWP_SHOWWINDOW = 0x40;
    private const nint HWND_TOP = 0;

    [DllImport("user32.dll")]
    private static extern nint GetWindow(nint window, uint relation);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ShowWindow(nint window, int command);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);
}
