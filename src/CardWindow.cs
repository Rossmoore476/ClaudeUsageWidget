using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace ClaudeUsageWidget;

/// <summary>A rounded card that opens beside the widget and closes when you click anywhere else.</summary>
public abstract class CardWindow : Window
{
    private DateTime _hiddenAt = DateTime.MinValue;
    private bool _wasOpenAtPress;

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

        Deactivated += (_, _) => HideCard();
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { e.Handled = true; HideCard(); } };
    }

    protected abstract UIElement BuildCard(Theme theme);

    internal void Build()
    {
        var theme = Theme.Current;
        Foreground = theme.Text;
        Content = BuildCard(theme);
    }

    /// <summary>
    /// Pressing the mouse on the widget takes focus from an open card, which hides it before the click arrives.
    /// Remember that it was open, so the click closes it instead of opening it again.
    /// </summary>
    public void NotePress() => _wasOpenAtPress = IsVisible || DateTime.UtcNow - _hiddenAt < TimeSpan.FromMilliseconds(400);

    /// <param name="anchor">The widget's box on screen, in pixels.</param>
    public bool Toggle(Rect anchor, bool isTaskbarVertical, double scale)
    {
        if (_wasOpenAtPress) { _wasOpenAtPress = false; HideCard(); return false; }

        Build();
        Opacity = 0;
        Show();
        UpdateLayout();
        Native.PlaceNextTo(new WindowInteropHelper(this).Handle, anchor, isTaskbarVertical, (int)Math.Round(10 * scale));
        Opacity = 1;
        Activate();
        return true;
    }

    public void HideCard()
    {
        if (!IsVisible) return;
        Hide();
        _hiddenAt = DateTime.UtcNow;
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
