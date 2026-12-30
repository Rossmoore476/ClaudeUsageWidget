using System.Globalization;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace ClaudeUsageWidget;

/// <summary>
/// The part that sits in the taskbar. It draws itself, and picks the largest layout that fits the space it was given:
/// bars, rings or stacked percentages on a horizontal taskbar, and rings with or without labels on a vertical one.
/// When those don't fit, it draws two bare bars with no box, which look and highlight like a system tray icon.
/// A small horizontal taskbar goes straight from full bars to bare ones. A vertical taskbar that shows button labels is wide enough for full bars.
/// The taskbar in tablet mode only ever gets bare bars, and two small rings while it's thin.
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

    /// <summary>The least width for stacked percentages: enough for "100%".</summary>
    private const double StackedMinWidth = 36;

    /// <summary>The least height for full bars on a wide vertical taskbar.</summary>
    private const double WideVerticalMinHeight = 32;

    /// <summary>The bars with no box: how thick they are, the gap between them, and the least room both need.</summary>
    private const double BareBar = 3, BareGap = 4, BareMinLength = BareBar * 2 + BareGap;

    /// <summary>The room a system tray icon takes up along the taskbar.</summary>
    private const double TrayIconLength = 32;

    /// <summary>The highlight on a system tray icon in tablet mode: its length along the taskbar, and the space above and below it. The bars don't get longer with it.</summary>
    private const double TabletIconLength = 44, TabletIconMargin = 6, TabletBarLength = 32;

    /// <summary>The rings on a thin taskbar, which is 24 high.</summary>
    private const double ThinRing = 12, ThinRingStroke = 2, ThinRingGap = 5;

    /// <summary>How long Windows fades the highlight on a system tray icon.</summary>
    private static readonly Duration HighlightFade = new(TimeSpan.FromMilliseconds(83));

    private static readonly DependencyProperty HighlightProperty = DependencyProperty.Register(
        nameof(Highlight), typeof(Color), typeof(UsageStrip), new FrameworkPropertyMetadata(NoHighlight, FrameworkPropertyMetadataOptions.AffectsRender));

    private static Color NoHighlight => Color.FromArgb(0, 255, 255, 255);

    /// <summary>Looks empty, but Windows sends clicks on fully see-through pixels to whatever is behind the widget.</summary>
    private static readonly Brush ClickCatcher = MakeClickCatcher();

    private Rect _pill;
    private bool _isHovered;
    private bool _isPressed;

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

    /// <summary>False leaves the widget's space on the taskbar empty, and lets clicks through.</summary>
    public bool IsShown { get; set; } = true;

    /// <summary>What the taskbar looks like. Set the four together, with <see cref="SetTaskbar"/>.</summary>
    internal TaskbarMode Mode { get; private set; }

    /// <summary>How far down the taskbar's buttons still are while it opens or closes.</summary>
    private double _slide;

    /// <summary>The middle of what shows of a thin taskbar, measured across it.</summary>
    private double _thinCenter;

    /// <summary>Where the tray icons start, along the taskbar. The widget's window can lie over them for a moment while the taskbar changes shape.</summary>
    private double _limit = double.PositiveInfinity;

    public bool Compact { get; set; }

    /// <summary>Draws the box behind the widget. The two bare bars never have one.</summary>
    public bool ShowBackground { get; set; } = true;

    public bool Terracotta { get; set; }
    public Theme Theme { get; set; } = Theme.Dark;
    public UsageStatus Status { get; set; } = UsageStatus.Loading;
    public UsageSnapshot? Snapshot { get; set; }

    /// <summary>The widget's visible box, for placing the flyout next to it.</summary>
    public Rect Pill => _pill;

    /// <summary>The highlight's fill right now, partway through a fade or not.</summary>
    private Color Highlight => (Color)GetValue(HighlightProperty);

    /// <summary>The small horizontal taskbar is 32 high instead of 48.</summary>
    private bool IsSmallHorizontal => !IsVertical && ActualHeight < 40;

    private Brush Track => ShowBackground ? Theme.Track : Theme.BareTrack;

    private bool HasNumbers => Status is UsageStatus.Ok or UsageStatus.Stale && Snapshot is not null;

    /// <summary>All in the widget's own units, from the corner of its window.</summary>
    internal void SetTaskbar(TaskbarMode mode, double slide, double thinCenter, double limit)
    {
        if (mode == Mode && slide == _slide && thinCenter == _thinCenter && limit == _limit) return;
        // The mouse doesn't get to leave a widget that disappears from under it.
        if (mode == TaskbarMode.TabletThin && _isHovered) { _isHovered = _isPressed = false; UpdateHighlight(); }
        (Mode, _slide, _thinCenter, _limit) = (mode, slide, thinCenter, limit);
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        _pill = Rect.Empty;
        if (!IsShown) return;
        var width = ActualWidth;
        var height = ActualHeight;
        var (along, across) = IsVertical ? (height, width) : (width, height);
        if (Mode == TaskbarMode.TabletThin)
        {
            DrawThin(dc, along);
            return;
        }
        if (along < BareMinLength || across < 24) return;

        if (Mode == TaskbarMode.Tablet) DrawTablet(dc, Math.Min(along, _limit), across);
        else if (IsWideVertical) DrawWideVertical(dc, width, height);
        else if (IsVertical) DrawVertical(dc, width, height);
        else DrawHorizontal(dc, width, height);
    }

    /// <summary>Two bare bars, or nothing. They move with the taskbar's own buttons, and end where the tray icons start.</summary>
    private void DrawTablet(DrawingContext dc, double end, double across)
    {
        if (end < BareMinLength || !double.IsFinite(_slide)) return;
        var length = Math.Min(TabletIconLength, end);
        var thickness = across - TabletIconMargin * 2;
        var box = IsVertical ? new Rect(TabletIconMargin, end - length, thickness, length) : new Rect(end - length, TabletIconMargin + _slide, length, thickness);
        DrawBareBars(dc, Items(), box, Math.Max(4, (thickness - TabletBarLength) / 2));
    }

    /// <summary>The room the rings on a thin taskbar need.</summary>
    internal double ThinLength => Items().Count is var count ? ThinRing * count + ThinRingGap * (count - 1) : 0;

    /// <summary>Two small rings, in the middle of the space there is.</summary>
    private void DrawThin(DrawingContext dc, double along)
    {
        var position = (along - ThinLength + ThinRing) / 2;
        foreach (var item in Items())
        {
            var center = IsVertical ? new Point(_thinCenter, position) : new Point(position, _thinCenter);
            DrawRing(dc, item, center, ThinRing, ThinRingStroke, Theme.BareTrack);
            position += ThinRing + ThinRingGap;
        }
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

        var items = Items();
        if (IsSmallHorizontal || width < StackedMinWidth)
        {
            var bareWidth = Math.Min(TrayIconLength, width);
            DrawBareBars(dc, items, new Rect(width - bareWidth, top, bareWidth, pillHeight));
            return;
        }

        var ring = Math.Min(34, pillHeight - 6);
        if (width < (items.Count == 2 ? ring * 2 + 22 : ring + 14))
        {
            var stackedWidth = Math.Min(44, width - 4);
            DrawStacked(dc, items, new Rect(width - stackedWidth - 4, top, stackedWidth, pillHeight));
            return;
        }

        var pillWidth = items.Count == 2 ? ring * 2 + 18 : ring + 10;
        DrawPill(dc, new Rect(width - pillWidth - 4, top, pillWidth, pillHeight));

        var x = _pill.X + (pillWidth - ring * items.Count - 7 * (items.Count - 1)) / 2;
        foreach (var item in items)
        {
            var center = new Point(x + ring / 2, height / 2);
            DrawRing(dc, item, center, ring, RingStroke, Track);
            DrawRingText(dc, item, center, ring);
            x += ring + 7;
        }
    }

    private void DrawWideVertical(DrawingContext dc, double width, double height)
    {
        if (height < WideVerticalMinHeight)
        {
            DrawBareBars(dc, Items(), BareBoxOnVertical(width, height));
            return;
        }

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
        if (height < (items.Count == 2 ? compact + 6 : 48))
        {
            DrawBareBars(dc, items, BareBoxOnVertical(width, height));
            return;
        }

        var pillHeight = labels ? tall : items.Count == 2 ? compact : 44;
        DrawPill(dc, new Rect(SidePadding, height - pillHeight - 4, pillWidth, pillHeight));

        var block = labels ? ring + 30 : ring;
        var gap = labels ? 9 : 6;
        var y = _pill.Y + (pillHeight - block * items.Count - gap * (items.Count - 1)) / 2;
        var center = width / 2;
        foreach (var item in items)
        {
            var size = Math.Min(ring, pillWidth - 6);
            DrawRing(dc, item, new Point(center, y + ring / 2), size, RingStroke, Track);
            DrawRingText(dc, item, new Point(center, y + ring / 2), size);
            if (labels)
            {
                DrawText(dc, item.Label, 10.5, Regular, Theme.Text, center, y + ring + 10, TextAlignment.Center, pillWidth - 4);
                DrawText(dc, item.Reset, 11, Regular, Theme.Muted, center, y + ring + 23.5, TextAlignment.Center, pillWidth - 4);
            }
            y += block + gap;
        }
    }

    /// <summary>One percentage per row, each with its bar underneath.</summary>
    private void DrawStacked(DrawingContext dc, List<Item> items, Rect box)
    {
        const double rowHeight = 17, bar = 2.5, gap = 2.5;
        DrawPill(dc, box);
        var narrow = box.Width < 38;
        double fontSize = narrow ? 10 : 10.5, padding = narrow ? 5 : 6, digits = fontSize * 0.7;

        var y = box.Y + (box.Height - rowHeight * items.Count) / 2 + (rowHeight - digits - gap - bar) / 2;
        foreach (var item in items)
        {
            DrawText(dc, item.Text, fontSize, SemiBold, item.Number, box.X + box.Width / 2, y + digits / 2, TextAlignment.Center, box.Width - 2);
            DrawBar(dc, item, new Rect(box.X + padding, y + digits + gap, box.Width - padding * 2, bar), Track, fillsDown: false);
            y += rowHeight;
        }
    }

    /// <summary>Just the bars, straight on the taskbar. They run across it: upright on a horizontal one, filling from the top, and flat on a vertical one.</summary>
    private void DrawBareBars(DrawingContext dc, List<Item> items, Rect box, double inset = 4)
    {
        // Whole screen pixels only. A line that starts partway through a pixel is smeared over one more, and looks thicker.
        var scale = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        double bar = Math.Round(BareBar * scale), gap = Math.Round(BareGap * scale);
        var end = Math.Floor((IsVertical ? box.Bottom : box.Right) * scale + 0.01);
        var start = Math.Ceiling((IsVertical ? box.Top : box.Left) * scale - 0.01);
        if (items.Count == 2) gap = Math.Min(gap, end - start - bar * 2);
        var lines = bar * items.Count + gap * (items.Count - 1);
        // The same number of pixels on both sides of the lines, so the box gives one up when they don't divide evenly.
        if ((end - start - lines) % 2 != 0) start++;
        box = IsVertical
            ? new Rect(box.X, start / scale, box.Width, (end - start) / scale)
            : new Rect(start / scale, box.Y, (end - start) / scale, box.Height);

        DrawBare(dc, box);
        var position = (start + (end - start - lines) / 2) / scale;
        foreach (var item in items)
        {
            var track = IsVertical
                ? new Rect(box.X + inset, position, box.Width - inset * 2, bar / scale)
                : new Rect(position, box.Y + inset, bar / scale, box.Height - inset * 2);
            DrawBar(dc, item, track, Theme.BareTrack, fillsDown: !IsVertical);
            position += (bar + gap) / scale;
        }
    }

    private static Rect BareBoxOnVertical(double width, double height)
    {
        var boxHeight = Math.Min(TrayIconLength, height);
        return new Rect(SidePadding, height - boxHeight, width - SidePadding * 2, boxHeight);
    }

    /// <summary>A box that can't be seen until the mouse is over it, like the one around a system tray icon.</summary>
    private void DrawBare(DrawingContext dc, Rect box)
    {
        _pill = box;
        dc.DrawRectangle(ClickCatcher, null, box);
        DrawHighlight(dc, box);
    }

    /// <summary>What Windows draws behind a system tray icon under the mouse. The fill fades in and out, but the border doesn't.</summary>
    private void DrawHighlight(DrawingContext dc, Rect box)
    {
        Pen? edge = null;
        if (_isHovered)
        {
            var (start, end) = Theme.IsHighlightLitFromTop ? (box.Top, box.Top + 3) : (box.Bottom, box.Bottom - 3);
            var stops = new GradientStopCollection { new(Theme.HighlightEdge, 0.33), new(Theme.HighlightEdgeFaded, 1) };
            edge = new Pen(new LinearGradientBrush(stops, new Point(0, start), new Point(0, end)) { MappingMode = BrushMappingMode.Absolute }, 1);
            edge.Freeze();
        }
        else if (Highlight.A == 0) return;

        var fill = new SolidColorBrush(Highlight);
        fill.Freeze();
        dc.DrawRoundedRectangle(fill, edge, Rect.Inflate(box, -0.5, -0.5), CornerRadius, CornerRadius);
    }

    private void UpdateHighlight()
    {
        var target = !_isHovered ? NoHighlight : _isPressed ? Theme.HighlightPressed : Theme.Highlight;
        BeginAnimation(HighlightProperty, new ColorAnimation(target, SystemParameters.ClientAreaAnimation ? HighlightFade : new Duration(TimeSpan.Zero)));
        InvalidateVisual();
    }

    private static void DrawBar(DrawingContext dc, Item item, Rect track, Brush trackBrush, bool fillsDown)
    {
        var thickness = Math.Min(track.Width, track.Height);
        var radius = thickness / 2;
        dc.DrawRoundedRectangle(trackBrush, null, track, radius, radius);
        if (item.Percent <= 0) return;

        var filled = Math.Max(thickness, (fillsDown ? track.Height : track.Width) * Math.Min(100, item.Percent) / 100);
        dc.DrawRoundedRectangle(item.Bar, null, fillsDown ? track with { Height = filled } : track with { Width = filled }, radius, radius);
    }

    private static Brush MakeClickCatcher()
    {
        var brush = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0));
        brush.Freeze();
        return brush;
    }

    private void DrawPill(DrawingContext dc, Rect rect)
    {
        if (!ShowBackground)
        {
            DrawBare(dc, rect);
            return;
        }

        _pill = rect;
        var line = new Pen(Theme.Line, 1);
        line.Freeze();
        dc.DrawRoundedRectangle(_isHovered ? Theme.SurfaceHover : Theme.Surface, line, Rect.Inflate(rect, -0.5, -0.5), CornerRadius, CornerRadius);
    }

    /// <summary>Windows' own hover highlights have tighter corners on a small horizontal taskbar and in tablet mode. Half a pixel less, for the middle of the border.</summary>
    private double CornerRadius => (IsSmallHorizontal || Mode != TaskbarMode.Normal ? 4 : 8) - 0.5;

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
            DrawBar(dc, item, track, Track, fillsDown: false);
            DrawText(dc, item.Text, fontSize, SemiBold, item.Number, right - 30, y, TextAlignment.Right, numberColumn);
            DrawText(dc, item.Reset, fontSize, Regular, Theme.Muted, right - 24, y, TextAlignment.Left, 28);
            y += rowHeight;
        }
    }

    /// <summary>What to say when there are no numbers.</summary>
    internal static string Message(UsageStatus status) => status switch
    {
        UsageStatus.NotInstalled => "Claude Code not found",
        UsageStatus.NoPlanLimits => "Sign in to see usage",
        _ => "Couldn't get usage",
    };

    private void DrawMessage(DrawingContext dc)
    {
        var text = Format(Message(Status), 12, Regular, Theme.Text, Math.Min(170, _pill.Width - 27));
        var x = _pill.X + (_pill.Width - text.Width - 15) / 2;
        var y = _pill.Y + _pill.Height / 2;
        dc.DrawEllipse(Theme.Dot, null, new Point(x + 3.5, y), 3.5, 3.5);
        dc.DrawText(text, new Point(x + 15, y - text.Height / 2));
    }

    private const double RingStroke = 2.5;

    private static void DrawRing(DrawingContext dc, Item item, Point center, double size, double stroke, Brush trackBrush)
    {
        var radius = (size - stroke) / 2;
        var track = new Pen(trackBrush, stroke);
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
    }

    private void DrawRingText(DrawingContext dc, Item item, Point center, double size)
    {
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

    protected override void OnMouseEnter(MouseEventArgs e) { _isHovered = true; UpdateHighlight(); }

    protected override void OnMouseLeave(MouseEventArgs e) { _isHovered = _isPressed = false; UpdateHighlight(); }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e) { e.Handled = true; Press(true, e); Pressed?.Invoke(false); }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) { e.Handled = true; Press(false, e); Clicked?.Invoke(false); }

    protected override void OnMouseRightButtonDown(MouseButtonEventArgs e) { e.Handled = true; Press(true, e); Pressed?.Invoke(true); }

    protected override void OnMouseRightButtonUp(MouseButtonEventArgs e) { e.Handled = true; Press(false, e); Clicked?.Invoke(true); }

    private void Press(bool isPressed, MouseButtonEventArgs e)
    {
        _isPressed = isPressed;
        // A finger doesn't hover. Without this, the highlight would stay on after a tap.
        if (e.StylusDevice is not null) _isHovered = isPressed;
        UpdateHighlight();
    }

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
