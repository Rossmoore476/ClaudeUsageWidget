using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace ClaudeUsageWidget;

/// <summary>A rounded card that opens beside the widget and closes when you click anywhere else.</summary>
public abstract class CardWindow : Window
{
    private const double Gap = 10;

    private readonly TranslateTransform _slide = new();
    private readonly Border _frame = new();
    private DateTime _hiddenAt = DateTime.MinValue;
    private bool _wasOpenAtPress;
    private EventHandler? _reveal;
    private Dock _side;
    private AnimationTimeline? _closing;

    protected CardWindow()
    {
        SizeToContent = SizeToContent.Height;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        Topmost = true;
        FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
        FontSize = 13;
        UseLayoutRounding = true;
        _frame.RenderTransform = _slide;
        Content = _frame;

        Deactivated += (_, _) => HideCard();
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { e.Handled = true; HideCard(); } };
    }

    protected double CardWidth { get; init; }

    /// <summary>Centers the card on the widget and slides it out from behind the taskbar and back again, like Start and quick settings.</summary>
    protected bool IsFlyout { get; init; }

    protected abstract UIElement BuildCard(Theme theme);

    internal void Build()
    {
        var theme = Theme.Current;
        Foreground = theme.Text;
        _frame.Child = BuildCard(theme);
    }

    /// <summary>
    /// Pressing the mouse on the widget takes focus from an open card, which closes it before the click arrives.
    /// Remember that it was open, so the click closes it instead of opening it again.
    /// </summary>
    public void NotePress() => _wasOpenAtPress = (IsVisible && _closing is null) || DateTime.UtcNow - _hiddenAt < TimeSpan.FromMilliseconds(400);

    /// <param name="anchor">The widget's box on screen, in pixels.</param>
    public bool Toggle(Rect anchor, bool isTaskbarVertical, double scale)
    {
        if (_wasOpenAtPress) { _wasOpenAtPress = false; HideCard(); return false; }

        // A flyout's window covers the gap too, so the card is cut off at the taskbar's edge while it slides.
        var side = _side = Native.TaskbarSide(anchor, isTaskbarVertical);
        var gap = IsFlyout ? Gap : 0;
        _frame.Padding = new Thickness(side == Dock.Left ? gap : 0, side == Dock.Top ? gap : 0, side == Dock.Right ? gap : 0, side == Dock.Bottom ? gap : 0);
        Width = CardWidth + (isTaskbarVertical ? gap : 0);

        Build();
        // Windows first shows what the window looked like last time, so keep it invisible until the new picture is ready.
        var handle = new WindowInteropHelper(this).EnsureHandle();
        Native.SetCloaked(handle, true);
        Show();
        UpdateLayout();
        Native.PlaceNextTo(handle, anchor, side, (int)Math.Round(Gap * scale), IsFlyout);
        _closing = null;
        _frame.IsHitTestVisible = true;
        MoveToStart();
        RevealWhenDrawn(handle);
        Activate();
        return true;
    }

    /// <summary>Uncloaks the window on the second frame, when the first one has been drawn, and starts the slide.</summary>
    private void RevealWhenDrawn(nint handle)
    {
        CancelReveal();
        var frames = 0;
        _reveal = (_, _) =>
        {
            if (++frames < 2) return;
            CancelReveal();
            Native.SetCloaked(handle, false);
            if (Slides) Slide(0, 250, new KeySpline(0, 0, 0, 1));
        };
        CompositionTarget.Rendering += _reveal;
    }

    private void CancelReveal()
    {
        CompositionTarget.Rendering -= _reveal;
        _reveal = null;
    }

    /// <summary>Off when "Animation effects" is off in Windows settings.</summary>
    private bool Slides => IsFlyout && SystemParameters.ClientAreaAnimation;

    private DependencyProperty SlideAxis => _side is Dock.Left or Dock.Right ? TranslateTransform.XProperty : TranslateTransform.YProperty;

    /// <summary>How far to move the card to put it behind the taskbar.</summary>
    private double HiddenOffset => _side switch { Dock.Left => -ActualWidth, Dock.Right => ActualWidth, Dock.Top => -ActualHeight, _ => ActualHeight };

    /// <summary>Puts the card behind the taskbar, or in its final place if it doesn't slide.</summary>
    private void MoveToStart()
    {
        _slide.BeginAnimation(TranslateTransform.XProperty, null);
        _slide.BeginAnimation(TranslateTransform.YProperty, null);
        _slide.X = _slide.Y = 0;
        if (Slides) _slide.SetValue(SlideAxis, HiddenOffset);
    }

    /// <summary>Slides the card from wherever it is now.</summary>
    private AnimationTimeline Slide(double to, int milliseconds, KeySpline easing, Action? done = null)
    {
        var slide = new DoubleAnimationUsingKeyFrames();
        slide.KeyFrames.Add(new SplineDoubleKeyFrame(to, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(milliseconds)), easing));
        if (done is not null) slide.Completed += (_, _) => done();
        _slide.BeginAnimation(SlideAxis, slide);
        return slide;
    }

    public void HideCard()
    {
        if (!IsVisible || _closing is not null) return;
        _hiddenAt = DateTime.UtcNow;
        var isDrawn = _reveal is null;
        CancelReveal();
        if (!Slides || !isDrawn) { Hide(); return; }

        _frame.IsHitTestVisible = false;
        AnimationTimeline? closing = null;
        closing = _closing = Slide(HiddenOffset, 170, new KeySpline(0.7, 0, 1, 0.5), () =>
        {
            if (_closing != closing) return; // Opened again in the meantime.
            _closing = null;
            Hide();
        });
    }

    protected static Border Card(Theme theme, UIElement child, Thickness padding) => new()
    {
        Background = theme.Card,
        BorderBrush = theme.Line,
        BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(16),
        Padding = padding,
        Child = child,
    };

    protected static Button FlatButton(Theme theme, UIElement content, Action onClick)
    {
        var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
        presenter.SetValue(HorizontalAlignmentProperty, new TemplateBindingExtension(HorizontalContentAlignmentProperty));
        presenter.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
        presenter.SetValue(MarginProperty, new TemplateBindingExtension(PaddingProperty));

        var border = new FrameworkElementFactory(typeof(Border), "Box");
        border.SetValue(Border.BackgroundProperty, Brushes.Transparent);
        border.SetValue(Border.CornerRadiusProperty, new CornerRadius(8));
        border.AppendChild(presenter);

        var template = new ControlTemplate(typeof(Button)) { VisualTree = border };
        var hover = new Trigger { Property = IsMouseOverProperty, Value = true };
        hover.Setters.Add(new Setter(Border.BackgroundProperty, theme.SurfaceHover, "Box"));
        template.Triggers.Add(hover);
        var disabled = new Trigger { Property = IsEnabledProperty, Value = false };
        disabled.Setters.Add(new Setter(OpacityProperty, 0.5));
        template.Triggers.Add(disabled);

        var button = new Button { Content = content, Template = template, Height = 32, Foreground = theme.Text, Cursor = Cursors.Hand, HorizontalContentAlignment = HorizontalAlignment.Center };
        button.Click += (_, _) => onClick();
        return button;
    }
}
