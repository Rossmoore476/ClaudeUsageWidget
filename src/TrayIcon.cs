using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ClaudeUsageWidget;

/// <summary>
/// The system tray icon: the widget's two bars at icon size. It opens the same cards as the widget.
/// WPF has no tray icon of its own, and the Windows Forms one can't say where it is, which the cards need to open beside it.
/// </summary>
public sealed class TrayIcon : IDisposable
{
    private const uint Id = 1;
    private static readonly TimeSpan RetryAfter = TimeSpan.FromSeconds(2);

    private readonly HwndSource _window;
    private readonly uint _taskbarCreated = RegisterWindowMessage("TaskbarCreated");
    private bool _isAdded;
    private DateTime _lastAttempt = DateTime.MinValue;
    private DateTime _lastKeyPress = DateTime.MinValue;
    private nint _icon;
    private string _look = "", _tip = "";
    private (Theme Theme, bool Terracotta, UsageStatus Status, UsageSnapshot? Snapshot) _content = (Theme.Dark, false, UsageStatus.Loading, null);

    public TrayIcon()
    {
        // Never shown. It can't be a message-only window, because those don't hear that Explorer has restarted.
        _window = new HwndSource(new HwndSourceParameters("Claude usage tray icon") { Width = 0, Height = 0, WindowStyle = WS_POPUP });
        _window.AddHook(OnMessage);
    }

    /// <summary>Mouse pressed on the icon. True for the right button.</summary>
    public event Action<bool>? Pressed;

    /// <summary>Icon clicked, or opened with the keyboard. True for the right button.</summary>
    public event Action<bool>? Clicked;

    public bool IsShown { get; private set; }

    /// <summary>Where the icon is on screen, in pixels. The mouse's position if Windows won't say.</summary>
    public Rect Bounds
    {
        get
        {
            var id = new NOTIFYICONIDENTIFIER { Size = Marshal.SizeOf<NOTIFYICONIDENTIFIER>(), Window = _window.Handle, Id = Id };
            if (Shell_NotifyIconGetRect(ref id, out var rect) == 0 && rect.Right > rect.Left) return new Rect(new Point(rect.Left, rect.Top), new Point(rect.Right, rect.Bottom));
            GetCursorPos(out var mouse);
            return new Rect(mouse.X, mouse.Y, 1, 1);
        }
    }

    /// <summary>Call this again now and then while the icon should be up. Explorer can turn it down while it's starting.</summary>
    public void Show()
    {
        IsShown = true;
        if (_isAdded || DateTime.UtcNow - _lastAttempt < RetryAfter) return;
        _lastAttempt = DateTime.UtcNow;
        Draw();
        var data = Data(NIF_MESSAGE | NIF_ICON | NIF_TIP | NIF_SHOWTIP);
        if (!Shell_NotifyIcon(NIM_ADD, ref data)) return;
        _isAdded = true;
        data.Version = NOTIFYICON_VERSION_4;
        Shell_NotifyIcon(NIM_SETVERSION, ref data);
    }

    public void Hide()
    {
        IsShown = false;
        _lastAttempt = DateTime.MinValue;
        if (!_isAdded) return;
        _isAdded = false;
        var data = Data(0);
        Shell_NotifyIcon(NIM_DELETE, ref data);
    }

    public void Update(Theme theme, bool terracotta, UsageStatus status, UsageSnapshot? snapshot)
    {
        _content = (theme, terracotta, status, snapshot);
        if (!_isAdded || !Draw()) return;
        var data = Data(NIF_ICON | NIF_TIP | NIF_SHOWTIP);
        Shell_NotifyIcon(NIM_MODIFY, ref data);
    }

    public void Dispose()
    {
        Hide();
        _window.Dispose();
        if (_icon != 0) DestroyIcon(_icon);
        _icon = 0;
    }

    /// <summary>Makes the picture and the tooltip. False when neither changed.</summary>
    private bool Draw()
    {
        var (theme, terracotta, status, snapshot) = _content;
        var size = Math.Max(16, GetSystemMetricsForDpi(SM_CXSMICON, Native.TaskbarDpi));
        var limits = status is UsageStatus.Ok or UsageStatus.Stale && snapshot is not null ? snapshot.TopTwo : [];
        var tip = Tooltip(status, snapshot);
        var look = $"{size} {theme == Theme.Dark} {terracotta} {status} {string.Join(" ", limits.Select(l => l.Percent))}";
        if (look == _look && tip == _tip) return false;

        _tip = tip;
        if (look == _look) return true;
        var png = Picture(size, theme, limits.Count == 0
            ? [(0, theme.Muted), (0, theme.Muted)]
            : limits.Select(l => (l.Percent, status == UsageStatus.Stale ? theme.Muted : theme.Bar(l.Percent, terracotta))).ToList());
        var icon = CreateIconFromResourceEx(png, png.Length, true, 0x00030000, size, size, 0);
        if (icon == 0) return true;
        // Explorer keeps its own copy, so the old one can go.
        if (_icon != 0) DestroyIcon(_icon);
        _icon = icon;
        _look = look;
        return true;
    }

    /// <summary>Upright bars that fill from the top, on whole pixels, as a PNG.</summary>
    internal static byte[] Picture(int size, Theme theme, IReadOnlyList<(double Percent, Brush Fill)> bars)
    {
        var scale = size / 16.0;
        double bar = Math.Round(3 * scale), gap = Math.Round(4 * scale), margin = Math.Round(scale);
        // An even amount of space is left over, so the bars are exactly in the middle.
        if ((size - bar * bars.Count - gap * (bars.Count - 1)) % 2 != 0) { if (bars.Count == 2) gap++; else bar++; }

        var x = (size - bar * bars.Count - gap * (bars.Count - 1)) / 2;
        var height = size - margin * 2;
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            foreach (var (percent, fill) in bars)
            {
                dc.DrawRoundedRectangle(theme.BareTrack, null, new Rect(x, margin, bar, height), bar / 2, bar / 2);
                if (percent > 0) dc.DrawRoundedRectangle(fill, null, new Rect(x, margin, bar, Math.Max(bar, height * Math.Min(100, percent) / 100)), bar / 2, bar / 2);
                x += bar + gap;
            }
        }

        var bitmap = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = new MemoryStream();
        png.Save(stream);
        return stream.ToArray();
    }

    private static string Tooltip(UsageStatus status, UsageSnapshot? snapshot)
    {
        var lines = status switch
        {
            UsageStatus.Loading => ["Checking…"],
            UsageStatus.Ok or UsageStatus.Stale when snapshot is not null => snapshot.TopTwo.Select(l => $"{l.LongLabel}: {Math.Round(l.Percent)}%"),
            _ => (IEnumerable<string>)[UsageStrip.Message(status)],
        };
        var tip = "Claude usage\n" + string.Join("\n", lines);
        return tip.Length < 128 ? tip : tip[..127];
    }

    private nint OnMessage(nint window, int message, nint wParam, nint lParam, ref bool handled)
    {
        if (message == _taskbarCreated)
        {
            // Explorer restarted, and forgot every icon.
            _isAdded = false;
            _lastAttempt = DateTime.MinValue;
            if (IsShown) Show();
            return 0;
        }
        if (message != WM_TRAY) return 0;

        handled = true;
        switch ((int)(lParam & 0xFFFF))
        {
            case WM_LBUTTONDOWN: Pressed?.Invoke(false); break;
            case WM_RBUTTONDOWN: Pressed?.Invoke(true); break;
            case NIN_SELECT: Clicked?.Invoke(false); break;
            case WM_CONTEXTMENU: Clicked?.Invoke(true); break;
            case NIN_KEYSELECT:
                // Enter sends this twice.
                if (DateTime.UtcNow - _lastKeyPress > TimeSpan.FromMilliseconds(300)) Clicked?.Invoke(false);
                _lastKeyPress = DateTime.UtcNow;
                break;
        }
        return 0;
    }

    private NOTIFYICONDATA Data(uint flags) => new()
    {
        Size = Marshal.SizeOf<NOTIFYICONDATA>(), Window = _window.Handle, Id = Id, Flags = flags, CallbackMessage = WM_TRAY, Icon = _icon, Tip = _tip, Info = "", InfoTitle = "",
    };

    private const int WS_POPUP = unchecked((int)0x80000000), SM_CXSMICON = 49;
    private const int WM_CONTEXTMENU = 0x7B, WM_LBUTTONDOWN = 0x201, WM_RBUTTONDOWN = 0x204, WM_USER = 0x400, NIN_SELECT = WM_USER, NIN_KEYSELECT = WM_USER + 1, WM_TRAY = WM_USER + 100;
    private const uint NIM_ADD = 0, NIM_MODIFY = 1, NIM_DELETE = 2, NIM_SETVERSION = 4, NOTIFYICON_VERSION_4 = 4;
    private const uint NIF_MESSAGE = 0x1, NIF_ICON = 0x2, NIF_TIP = 0x4, NIF_SHOWTIP = 0x80;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NOTIFYICONDATA
    {
        public int Size;
        public nint Window;
        public uint Id, Flags, CallbackMessage;
        public nint Icon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Tip;
        public uint State, StateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Info;
        public uint Version;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string InfoTitle;
        public uint InfoFlags;
        public Guid Guid;
        public nint BalloonIcon;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NOTIFYICONIDENTIFIER { public int Size; public nint Window; public uint Id; public Guid Guid; }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int X, Y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "Shell_NotifyIconW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool Shell_NotifyIcon(uint message, ref NOTIFYICONDATA data);

    [DllImport("shell32.dll")]
    private static extern int Shell_NotifyIconGetRect(ref NOTIFYICONIDENTIFIER id, out RECT rect);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint RegisterWindowMessage(string name);

    [DllImport("user32.dll")]
    private static extern nint CreateIconFromResourceEx(byte[] data, int length, [MarshalAs(UnmanagedType.Bool)] bool isIcon, uint version, int width, int height, uint flags);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(nint icon);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetCursorPos(out POINT point);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetricsForDpi(int index, uint dpi);
}
