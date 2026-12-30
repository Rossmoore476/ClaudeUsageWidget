using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;

namespace ClaudeUsageWidget;

/// <summary>
/// Tablet is the taller taskbar a 2-in-1 has while it's used as a tablet, and TabletThin is that taskbar while it's tucked away,
/// with only the clock and a few status icons showing.
/// </summary>
internal enum TaskbarMode { Normal, Tablet, TabletThin }

internal static class Native
{
    /// <summary>True when the window really sits inside a taskbar. Windows can refuse to put it there.</summary>
    public static bool IsInTaskbar(nint window)
    {
        var name = new StringBuilder(64);
        return GetClassName(GetAncestor(window, GA_PARENT), name, name.Capacity) > 0 && name.ToString() is "Shell_TrayWnd" or "Shell_SecondaryTrayWnd";
    }

    /// <summary>True when the window is inside a taskbar and has room there. Deskband11Lib cuts it down to nothing when it doesn't.</summary>
    public static bool HasRoomInTaskbar(nint window) => IsInTaskbar(window) && IsWindowVisible(window) && GetWindowRgnBox(window, out _) != NULLREGION;

    public static nint Taskbar => FindWindow(TaskbarClass, null);

    /// <summary>The part of the taskbar with the tray icons and the clock.</summary>
    public static nint TrayArea => FindWindowEx(Taskbar, 0, "TrayNotifyWnd", null);

    public static Rect BoundsOf(nint window) => GetWindowRect(window, out var r) ? ToRect(r) : Rect.Empty;

    public static Dock TaskbarEdge => TaskbarSide(BoundsOf(Taskbar), IsTaskbarVertical);

    public static uint TaskbarDpi => GetDpiForWindow(FindWindow(TaskbarClass, null)) is > 0 and var dpi ? dpi : 96;

    public static bool IsTaskbarVertical => GetWindowRect(FindWindow(TaskbarClass, null), out var r) && r.Bottom - r.Top > r.Right - r.Left;

    /// <param name="strip">The part of the taskbar that shows while it's thin, in pixels from the corner of its window. Otherwise empty.</param>
    public static TaskbarMode GetTaskbarMode(out Rect strip)
    {
        strip = Rect.Empty;
        var taskbar = FindWindow(TaskbarClass, null);
        if (GetSystemMetrics(SM_CONVERTIBLESLATEMODE) != 0 || !GetWindowRect(taskbar, out var rect)) return TaskbarMode.Normal;
        var info = InfoOf(MonitorFromWindow(taskbar, MONITOR_DEFAULTTONEAREST));
        Rect? visible = GetWindowRgnBox(taskbar, out var region) > NULLREGION ? ToRect(region) : null;
        var mode = TaskbarModeOf(ToRect(rect), ToRect(info.Monitor), ToRect(info.Work), visible);
        if (mode == TaskbarMode.TabletThin) strip = visible!.Value;
        return mode;
    }

    /// <summary>
    /// Windows has no direct way to ask, so this goes by what it does to the taskbar's window in tablet posture. It only keeps apps off
    /// the thin strip, so the taskbar is thicker than the space set aside for it. While it's thin, its window is clipped to that strip.
    /// The posture alone isn't enough, because desktop PCs can report it too, and the tablet taskbar can be turned off in Settings.
    /// </summary>
    internal static TaskbarMode TaskbarModeOf(Rect taskbar, Rect monitor, Rect work, Rect? visible)
    {
        var isVertical = taskbar.Height > taskbar.Width;
        var thickness = isVertical ? taskbar.Width : taskbar.Height;
        var setAside = isVertical ? monitor.Width - work.Width : monitor.Height - work.Height;
        if (setAside <= 0 || setAside >= thickness) return TaskbarMode.Normal;
        return visible is { } v && (isVertical ? v.Width : v.Height) < thickness ? TaskbarMode.TabletThin : TaskbarMode.Tablet;
    }

    /// <summary>The screen edge the taskbar is on.</summary>
    public static Dock TaskbarSide(Rect anchor, bool isTaskbarVertical)
    {
        var (center, info) = MonitorOf(anchor);
        if (isTaskbarVertical) return center.X < (info.Monitor.Left + info.Monitor.Right) / 2 ? Dock.Left : Dock.Right;
        return center.Y < (info.Monitor.Top + info.Monitor.Bottom) / 2 ? Dock.Top : Dock.Bottom;
    }

    /// <summary>
    /// Moves a card's window beside the anchor, on the side facing the middle of the screen.
    /// A flyout is centered on the anchor, and its window includes the gap between the card and the taskbar.
    /// </summary>
    public static void PlaceNextTo(nint window, Rect anchor, Dock taskbarSide, int gap, bool isFlyout)
    {
        GetWindowRect(window, out var size);
        int width = size.Right - size.Left, height = size.Bottom - size.Top;
        var isVertical = taskbarSide is Dock.Left or Dock.Right;
        var included = isFlyout ? gap : 0;
        if (isVertical) width -= included; else height -= included;

        var (center, info) = MonitorOf(anchor);
        int x = isFlyout ? center.X - width / 2 : (int)anchor.Right - width, y = isFlyout ? center.Y - height / 2 : (int)anchor.Bottom - height;
        if (isVertical) x = taskbarSide == Dock.Left ? (int)anchor.Right + gap : (int)anchor.Left - gap - width;
        else y = taskbarSide == Dock.Top ? (int)anchor.Bottom + gap : (int)anchor.Top - gap - height;

        // Stay inside the work area, which leaves out the taskbar. A tablet taskbar is thicker than that, so leave out its window too.
        var work = info.Work;
        var taskbar = FindWindow(TaskbarClass, null);
        if (MonitorFromWindow(taskbar, MONITOR_DEFAULTTONEAREST) == MonitorFromPoint(center, MONITOR_DEFAULTTONEAREST) && GetWindowRect(taskbar, out var bar))
        {
            if (taskbarSide == Dock.Left) work.Left = Math.Max(work.Left, bar.Right);
            if (taskbarSide == Dock.Right) work.Right = Math.Min(work.Right, bar.Left);
            if (taskbarSide == Dock.Top) work.Top = Math.Max(work.Top, bar.Bottom);
            if (taskbarSide == Dock.Bottom) work.Bottom = Math.Min(work.Bottom, bar.Top);
        }
        x = Math.Clamp(x, work.Left + gap, Math.Max(work.Left + gap, work.Right - gap - width));
        y = Math.Clamp(y, work.Top + gap, Math.Max(work.Top + gap, work.Bottom - gap - height));
        if (taskbarSide == Dock.Left) x -= included;
        if (taskbarSide == Dock.Top) y -= included;
        SetWindowPos(window, 0, x, y, 0, 0, SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE);
    }

    private static (POINT Center, MONITORINFO Info) MonitorOf(Rect anchor)
    {
        var center = new POINT { X = (int)(anchor.X + anchor.Width / 2), Y = (int)(anchor.Y + anchor.Height / 2) };
        return (center, InfoOf(MonitorFromPoint(center, MONITOR_DEFAULTTONEAREST)));
    }

    private static MONITORINFO InfoOf(nint monitor)
    {
        var info = new MONITORINFO { Size = Marshal.SizeOf<MONITORINFO>() };
        GetMonitorInfo(monitor, ref info);
        return info;
    }

    private static Rect ToRect(RECT r) => new(new Point(r.Left, r.Top), new Point(r.Right, r.Bottom));

    /// <summary>A cloaked window is open and can have focus, but Windows doesn't draw it.</summary>
    public static void SetCloaked(nint window, bool isCloaked)
    {
        var value = isCloaked ? 1 : 0;
        _ = DwmSetWindowAttribute(window, DWMWA_CLOAK, ref value, sizeof(int));
    }

    private const string TaskbarClass = "Shell_TrayWnd";
    private const int SM_CONVERTIBLESLATEMODE = 0x2003, NULLREGION = 1;
    private const uint DWMWA_CLOAK = 13;
    private const uint GA_PARENT = 1, MONITOR_DEFAULTTONEAREST = 2, SWP_NOSIZE = 0x1, SWP_NOZORDER = 0x4, SWP_NOACTIVATE = 0x10;

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int X, Y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MONITORINFO { public int Size; public RECT Monitor, Work; public uint Flags; }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(nint window, uint attribute, ref int value, int size);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint FindWindow(string name, string? title);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint FindWindowEx(nint parent, nint after, string name, string? title);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int index);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(nint window);

    [DllImport("user32.dll")]
    private static extern int GetWindowRgnBox(nint window, out RECT rect);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(nint window);

    [DllImport("user32.dll")]
    private static extern nint MonitorFromWindow(nint window, uint flags);

    [DllImport("user32.dll")]
    private static extern nint GetAncestor(nint window, uint flags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(nint window, StringBuilder name, int max);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(nint window, out RECT rect);

    [DllImport("user32.dll")]
    private static extern nint MonitorFromPoint(POINT point, uint flags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfo(nint monitor, ref MONITORINFO info);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);
}
