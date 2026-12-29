using System.Runtime.InteropServices;
using System.Text;
using System.Windows;

namespace ClaudeUsageWidget;

internal static class Native
{
    /// <summary>True when the window really sits inside a taskbar. Windows can refuse to put it there.</summary>
    public static bool IsInTaskbar(nint window)
    {
        var name = new StringBuilder(64);
        return GetClassName(GetAncestor(window, GA_PARENT), name, name.Capacity) > 0 && name.ToString() is "Shell_TrayWnd" or "Shell_SecondaryTrayWnd";
    }

    /// <summary>Moves a window beside the anchor, on the side facing the middle of the screen.</summary>
    public static void PlaceNextTo(nint window, Rect anchor, bool isTaskbarVertical, int gap)
    {
        GetWindowRect(window, out var size);
        int width = size.Right - size.Left, height = size.Bottom - size.Top;

        var center = new POINT { X = (int)(anchor.X + anchor.Width / 2), Y = (int)(anchor.Y + anchor.Height / 2) };
        var info = new MONITORINFO { Size = Marshal.SizeOf<MONITORINFO>() };
        GetMonitorInfo(MonitorFromPoint(center, MONITOR_DEFAULTTONEAREST), ref info);

        int x = (int)anchor.Right - width, y = (int)anchor.Bottom - height;
        if (isTaskbarVertical) x = center.X < (info.Monitor.Left + info.Monitor.Right) / 2 ? (int)anchor.Right + gap : (int)anchor.Left - gap - width;
        else y = center.Y < (info.Monitor.Top + info.Monitor.Bottom) / 2 ? (int)anchor.Bottom + gap : (int)anchor.Top - gap - height;

        // Stay inside the work area, which leaves out the taskbar.
        var work = info.Work;
        x = Math.Clamp(x, work.Left + gap, Math.Max(work.Left + gap, work.Right - gap - width));
        y = Math.Clamp(y, work.Top + gap, Math.Max(work.Top + gap, work.Bottom - gap - height));
        SetWindowPos(window, 0, x, y, 0, 0, SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE);
    }

    private const uint GA_PARENT = 1, MONITOR_DEFAULTTONEAREST = 2, SWP_NOSIZE = 0x1, SWP_NOZORDER = 0x4, SWP_NOACTIVATE = 0x10;

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int X, Y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MONITORINFO { public int Size; public RECT Monitor, Work; public uint Flags; }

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
