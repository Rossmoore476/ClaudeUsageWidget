using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;

namespace ClaudeUsageWidget;

internal static class Native
{
    /// <summary>True when the window really sits inside a taskbar. Windows can refuse to put it there.</summary>
    public static bool IsInTaskbar(nint window)
    {
        var name = new StringBuilder(64);
        return GetClassName(GetAncestor(window, GA_PARENT), name, name.Capacity) > 0 && name.ToString() is "Shell_TrayWnd" or "Shell_SecondaryTrayWnd";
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

        // Stay inside the work area, which leaves out the taskbar.
        var work = info.Work;
        x = Math.Clamp(x, work.Left + gap, Math.Max(work.Left + gap, work.Right - gap - width));
        y = Math.Clamp(y, work.Top + gap, Math.Max(work.Top + gap, work.Bottom - gap - height));
        if (taskbarSide == Dock.Left) x -= included;
        if (taskbarSide == Dock.Top) y -= included;
        SetWindowPos(window, 0, x, y, 0, 0, SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE);
    }

    private static (POINT Center, MONITORINFO Info) MonitorOf(Rect anchor)
    {
        var center = new POINT { X = (int)(anchor.X + anchor.Width / 2), Y = (int)(anchor.Y + anchor.Height / 2) };
        var info = new MONITORINFO { Size = Marshal.SizeOf<MONITORINFO>() };
        GetMonitorInfo(MonitorFromPoint(center, MONITOR_DEFAULTTONEAREST), ref info);
        return (center, info);
    }

    /// <summary>A cloaked window is open and can have focus, but Windows doesn't draw it.</summary>
    public static void SetCloaked(nint window, bool isCloaked)
    {
        var value = isCloaked ? 1 : 0;
        _ = DwmSetWindowAttribute(window, DWMWA_CLOAK, ref value, sizeof(int));
    }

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
