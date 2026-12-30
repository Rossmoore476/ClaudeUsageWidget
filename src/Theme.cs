using System.Windows.Media;
using Microsoft.Win32;

namespace ClaudeUsageWidget;

/// <summary>The colors from the design, for dark and light taskbars.</summary>
public sealed class Theme
{
    public required Brush Surface { get; init; }
    public required Brush SurfaceHover { get; init; }
    public required Brush Card { get; init; }
    public required Brush Line { get; init; }
    public required Brush Text { get; init; }
    public required Brush Muted { get; init; }
    public required Brush Track { get; init; }
    /// <summary>The track for bars drawn straight on the taskbar. See-through, because the taskbar's own color varies.</summary>
    public required Brush BareTrack { get; init; }
    public required Brush Blue { get; init; }
    public required Brush Terracotta { get; init; }
    public required Brush Amber { get; init; }
    public required Brush Red { get; init; }
    public Brush Dot { get; } = Make("#D97757");

    /// <summary>
    /// The highlight behind the system tray icons, with the values Windows' own taskbar styles use (ShellTaskbarItem in Taskbar.View).
    /// Its border fades over the first 3 pixels, from the top on a dark taskbar and from the bottom on a light one.
    /// </summary>
    public required Color Highlight { get; init; }
    public required Color HighlightPressed { get; init; }
    public required Color HighlightEdge { get; init; }
    public required Color HighlightEdgeFaded { get; init; }
    public required bool IsHighlightLitFromTop { get; init; }

    public static Theme Dark { get; } = new()
    {
        Surface = Make("#30302E"), SurfaceHover = Make("#3B3A37"), Card = Make("#2B2B29"), Line = Make("#454440"),
        Text = Make("#FAF9F5"), Muted = Make("#B9B7AD"), Track = Make("#55534E"), BareTrack = Make("#66B9B7AD"),
        Blue = Make("#4A8FE7"), Terracotta = Make("#D97757"), Amber = Make("#E3B04B"), Red = Make("#F28B7D"),
        Highlight = Color.FromArgb(0x0F, 255, 255, 255), HighlightPressed = Color.FromArgb(0x0A, 255, 255, 255),
        HighlightEdge = Color.FromArgb(0x1A, 255, 255, 255), HighlightEdgeFaded = Color.FromArgb(0x0F, 255, 255, 255), IsHighlightLitFromTop = true,
    };

    public static Theme Light { get; } = new()
    {
        Surface = Make("#FAF9F5"), SurfaceHover = Make("#FFFFFF"), Card = Make("#FAF9F5"), Line = Make("#DDDACF"),
        Text = Make("#141413"), Muted = Make("#5F5E58"), Track = Make("#DAD7CB"), BareTrack = Make("#665F5E58"),
        Blue = Make("#2A6FC9"), Terracotta = Make("#C15F3C"), Amber = Make("#8A5A00"), Red = Make("#B3352A"),
        Highlight = Color.FromArgb(0x80, 255, 255, 255), HighlightPressed = Color.FromArgb(0x4C, 255, 255, 255),
        HighlightEdge = Color.FromArgb(0x0F, 0, 0, 0), HighlightEdgeFaded = Color.FromArgb(0x05, 0, 0, 0), IsHighlightLitFromTop = false,
    };

    /// <summary>Follows the taskbar's own color mode, which Windows sets apart from the one for apps.</summary>
    public static Theme Current
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("SystemUsesLightTheme") is 1 ? Light : Dark;
        }
    }

    /// <summary>Blue (or terracotta) normally, amber from 80%, red at the limit.</summary>
    public Brush Bar(double percent, bool terracotta) => Level(percent) ?? (terracotta ? Terracotta : Blue);

    public Brush Number(double percent) => Level(percent) ?? Text;

    private Brush? Level(double percent) => percent >= 100 ? Red : percent >= 80 ? Amber : null;

    private static SolidColorBrush Make(string hex)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        brush.Freeze();
        return brush;
    }
}
