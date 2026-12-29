using System.Globalization;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Input;
using System.Windows.Media;

namespace ClaudeUsageWidget;

/// <summary>
/// The part that sits in the taskbar. It draws itself, and picks the largest layout that fits the space it was given:
/// bars or rings on a horizontal taskbar, rings with or without labels on a vertical one, and one ring when space is tight.
/// A vertical taskbar that shows button labels is wide enough for bars, so it always gets those.
/// </summary>
public sealed class UsageStrip : FrameworkElement
{
    private static readonly Typeface Regular = new(new FontFamily("Segoe UI Variable Text, Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
    private static readonly Typeface SemiBold = new(new FontFamily("Segoe UI Variable Text, Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);

    /// <summary>The most room the widget asks for along the taskbar.</summary>
    public const double PreferredLength = 222;

    private const double BarsWidth = 214;
    private const double WideVerticalWidth = 150;

    /// <summary>Space beside the box on a vertical taskbar. Same as the hover highlight on the system tray icons.</summary>
    private const double SidePadding = 4;

    private Rect _pill;
    private bool _isHovered;

    public UsageStrip()
    {
        SnapsToDevicePixels = true;
        Cursor = Cursors.Hand;
    }

    /// <summary>Mouse pressed on the widget. True for the right button.</summary>
    public event Action<bool>? Pressed;

    /// <summary>Mouse released on the widget. True for the right button.</summary>
    public event Action<bool>? Clicked;

    public bool IsVertical { get; set; }

    /// <summary>True on a vertical taskbar that is wide because its buttons show labels. Compact has no effect there.</summary>
    public bool IsWideVertical => IsVertical && ActualWidth >= WideVerticalWidth;

    public bool Compact { get; set; }
    public bool Terracotta { get; set; }
    public Theme Theme { get; set; } = Theme.Dark;
    public UsageStatus Status { get; set; } = UsageStatus.Loading;
    public UsageSnapshot? Snapshot { get; set; }

    /// <summary>The widget's visible box, for placing the flyout next to it.</summary>
    public Rect Pill => _pill;

    private bool HasNumbers => Status is UsageStatus.Ok or UsageStatus.Stale && Snapshot is not null;

    protected override void OnRender(DrawingContext dc)
    {
        _pill = Rect.Empty;
        var width = ActualWidth;
        var height = ActualHeight;
        if (width < 24 || height < 24) return;

        if (IsWideVertical) DrawWideVertical(dc, width, height);
        else if (IsVertical) DrawVertical(dc, width, height);
        else DrawHorizontal(dc, width, height);
    }

    private void DrawHorizontal(DrawingContext dc, double width, double height)
    {
        var pillHeight = Math.Min(40, height - 4);
        var top = (height - pillHeight) / 2;

        if (!Compact && width >= BarsWidth + 4)
        {
            DrawPill(dc, new Rect(width - BarsWidth - 4, top, BarsWidth, pillHeight));
            DrawBarsOrMessage(dc);
            return;
        }

        var ring = Math.Min(34, pillHeight - 6);
        var items = Items();
        if (width < ring * 2 + 22 || items.Count < 2) items = [Highest(items)];
        var pillWidth = items.Count == 2 ? ring * 2 + 18 : ring + 10;
        DrawPill(dc, new Rect(width - pillWidth - 4, top, pillWidth, pillHeight));

        var x = _pill.X + (pillWidth - ring * items.Count - 7 * (items.Count - 1)) / 2;
        foreach (var item in items)
        {
            DrawRing(dc, item, new Point(x + ring / 2, height / 2), ring);
            x += ring + 7;
        }
    }

    private void DrawWideVertical(DrawingContext dc, double width, double height)
    {
        var pillHeight = Math.Min(40, height - 4);
        DrawPill(dc, new Rect(SidePadding, Math.Max(0, height - pillHeight - 4), width - SidePadding * 2, pillHeight));
        DrawBarsOrMessage(dc);
    }

    private void DrawVertical(DrawingContext dc, double width, double height)
    {
        const double ring = 34, tall = 152, compact = 86;
        var pillWidth = width - SidePadding * 2;
        var items = Items();
        var labels = !Compact && height >= tall + 6 && items.Count == 2;
        if (!labels && (height < compact + 6 || items.Count < 2)) items = [Highest(items)];
        var pillHeight = labels ? tall : items.Count == 2 ? compact : 44;
        DrawPill(dc, new Rect(SidePadding, height - pillHeight - 4, pillWidth, pillHeight));

        var block = labels ? ring + 30 : ring;
        var gap = labels ? 9 : 6;
        var y = _pill.Y + (pillHeight - block * items.Count - gap * (items.Count - 1)) / 2;
        var center = width / 2;
        foreach (var item in items)
        {
            DrawRing(dc, item, new Point(center, y + ring / 2), Math.Min(ring, pillWidth - 6));
            if (labels)
            {
                DrawText(dc, item.Label, 10.5, Regular, Theme.Text, center, y + ring + 10, TextAlignment.Center, pillWidth - 4);
                DrawText(dc, item.Reset, 11, Regular, Theme.Muted, center, y + ring + 23.5, TextAlignment.Center, pillWidth - 4);
            }
            y += block + gap;
        }
    }

    private void DrawPill(DrawingContext dc, Rect rect)
    {
        _pill = rect;
        var line = new Pen(Theme.Line, 1);
        line.Freeze();
        // Windows' own hover highlights have tighter corners on a small horizontal taskbar, which is 32 high instead of 48.
        var radius = (!IsVertical && ActualHeight < 40 ? 4 : 8) - 0.5;
        dc.DrawRoundedRectangle(_isHovered ? Theme.SurfaceHover : Theme.Surface, line, Rect.Inflate(rect, -0.5, -0.5), radius, radius);
    }

    private void DrawBarsOrMessage(DrawingContext dc)
    {
        if (Status is UsageStatus.NotInstalled or UsageStatus.NoPlanLimits or UsageStatus.Failed) DrawMessage(dc);
        else DrawBars(dc);
    }

    private void DrawBars(DrawingContext dc)
    {
        // The bar takes the width the text leaves over. A narrow box has tighter columns, to leave more for it.
        var narrow = _pill.Width < BarsWidth;
        double padding = narrow ? 8 : 10, labelColumn = narrow ? 44 : 52, numberColumn = narrow ? 32 : 38;
        var rowHeight = Math.Min(17, (_pill.Height - 4) / 2);
        var fontSize = rowHeight < 15 ? 11 : 12;
        var left = _pill.X + padding;
        var right = _pill.Right - padding;
        var trackWidth = right - left - labelColumn - 6 - numberColumn - 30;
        var y = _pill.Y + _pill.Height / 2 - rowHeight / 2;

        var items = Items();
        if (items.Count == 1) y += rowHeight / 2;
        foreach (var item in items)
        {
            DrawText(dc, item.Label, fontSize, Regular, Theme.Muted, left, y, TextAlignment.Left, labelColumn - 4);
            var track = new Rect(left + labelColumn, y - 1.5, trackWidth, 3);
            dc.DrawRoundedRectangle(Theme.Track, null, track, 1.5, 1.5);
            if (item.Percent > 0) dc.DrawRoundedRectangle(item.Bar, null, track with { Width = Math.Max(3, track.Width * item.Percent / 100) }, 1.5, 1.5);
            DrawText(dc, item.Text, fontSize, SemiBold, item.Number, right - 30, y, TextAlignment.Right, numberColumn);
            DrawText(dc, item.Reset, fontSize, Regular, Theme.Muted, right - 24, y, TextAlignment.Left, 28);
            y += rowHeight;
        }
    }

    private void DrawMessage(DrawingContext dc)
    {
        var message = Status switch
        {
            UsageStatus.NotInstalled => "Claude Code not found",
            UsageStatus.NoPlanLimits => "Sign in to see usage",
            _ => "Couldn't get usage",
        };
        var text = Format(message, 12, Regular, Theme.Text, Math.Min(170, _pill.Width - 27));
        var x = _pill.X + (_pill.Width - text.Width - 15) / 2;
        var y = _pill.Y + _pill.Height / 2;
        dc.DrawEllipse(Theme.Dot, null, new Point(x + 3.5, y), 3.5, 3.5);
        dc.DrawText(text, new Point(x + 15, y - text.Height / 2));
    }

    private void DrawRing(DrawingContext dc, Item item, Point center, double size)
    {
        const double stroke = 2.5;
        var radius = (size - stroke) / 2;
        var track = new Pen(Theme.Track, stroke);
        track.Freeze();
        dc.DrawEllipse(null, track, center, radius, radius);

        if (item.Percent > 0)
        {
            var pen = new Pen(item.Bar, stroke) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            pen.Freeze();
            if (item.Percent >= 100) dc.DrawEllipse(null, pen, center, radius, radius);
            else
            {
                var angle = item.Percent / 100 * 2 * Math.PI;
                var arc = new StreamGeometry();
                using (var g = arc.Open())
                {
                    g.BeginFigure(new Point(center.X, center.Y - radius), false, false);
                    g.ArcTo(new Point(center.X + radius * Math.Sin(angle), center.Y - radius * Math.Cos(angle)), new Size(radius, radius), 0, item.Percent > 50, SweepDirection.Clockwise, true, false);
                }
                arc.Freeze();
                dc.DrawGeometry(null, pen, arc);
            }
        }

        var text = item.Percent >= 100 ? "100" : item.Text;
        DrawText(dc, text, 10.5 * Math.Min(1, size / 32), SemiBold, item.Number, center.X, center.Y, TextAlignment.Center, size);
    }

    private sealed record Item(string Label, string Text, string Reset, double Percent, Brush Bar, Brush Number);

    private List<Item> Items()
    {
        if (!HasNumbers)
            return [new Item("Session", "–", "–", 0, Theme.Track, Theme.Muted), new Item("Week", "–", "–", 0, Theme.Track, Theme.Muted)];

        var now = DateTimeOffset.Now;
        var stale = Status == UsageStatus.Stale;
        return Snapshot!.TopTwo.Select(l => new Item(
            l.ShortLabel,
            $"{Math.Round(l.Percent)}%",
            l.ShortReset(now),
            l.Percent,
            stale ? Theme.Muted : Theme.Bar(l.Percent, Terracotta),
            stale ? Theme.Muted : Theme.Number(l.Percent))).ToList();
    }

    private static Item Highest(List<Item> items) => items.MaxBy(i => i.Percent)!;

    private FormattedText Format(string text, double size, Typeface face, Brush brush, double maxWidth) =>
        new(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, face, size, brush, VisualTreeHelper.GetDpi(this).PixelsPerDip)
        { MaxTextWidth = Math.Max(1, maxWidth), MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis };

    /// <summary>Draws one line of text, centered vertically on y. x is the left edge, center or right edge, by alignment.</summary>
    private void DrawText(DrawingContext dc, string text, double size, Typeface face, Brush brush, double x, double y, TextAlignment align, double maxWidth)
    {
        var formatted = Format(text, size, face, brush, maxWidth);
        var left = align switch { TextAlignment.Center => x - formatted.Width / 2, TextAlignment.Right => x - formatted.Width, _ => x };
        dc.DrawText(formatted, new Point(left, y - formatted.Height / 2));
    }

    // Only the box itself takes clicks. The rest of the reserved space stays out of the way.
    protected override HitTestResult? HitTestCore(PointHitTestParameters p) => _pill.Contains(p.HitPoint) ? new PointHitTestResult(this, p.HitPoint) : null;

    protected override void OnMouseEnter(MouseEventArgs e) { _isHovered = true; InvalidateVisual(); }

    protected override void OnMouseLeave(MouseEventArgs e) { _isHovered = false; InvalidateVisual(); }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e) { e.Handled = true; Pressed?.Invoke(false); }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) { e.Handled = true; Clicked?.Invoke(false); }

    protected override void OnMouseRightButtonDown(MouseButtonEventArgs e) { e.Handled = true; Pressed?.Invoke(true); }

    protected override void OnMouseRightButtonUp(MouseButtonEventArgs e) { e.Handled = true; Clicked?.Invoke(true); }

    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    private sealed class Peer(UsageStrip owner) : FrameworkElementAutomationPeer(owner)
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Text;

        protected override string GetNameCore()
        {
            var strip = (UsageStrip)Owner;
            if (!strip.HasNumbers) return "Claude usage, no numbers yet";
            var now = DateTimeOffset.Now;
            return "Claude usage. " + string.Join(". ", strip.Snapshot!.Limits.Select(l => $"{l.LongLabel}, {Math.Round(l.Percent)} percent, {l.LongReset(now)}"));
        }
    }
}
