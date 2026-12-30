using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace ClaudeUsageWidget;

/// <summary>
/// The right-click menu. A normal WPF menu closes itself or gets stuck open when it's opened from inside Explorer's taskbar,
/// so this uses the same card as the flyout.
/// </summary>
public sealed class MenuCard : CardWindow
{
    private readonly UsageService _usage;
    private readonly Settings _settings;
    private readonly Func<bool> _canCompact;
    private readonly Action _settingsChanged;
    private readonly Action _quit;

    public MenuCard(UsageService usage, Settings settings, Func<bool> canCompact, Action settingsChanged, Action quit)
    {
        _usage = usage;
        _settings = settings;
        _canCompact = canCompact;
        _settingsChanged = settingsChanged;
        _quit = quit;
        Title = "Claude usage widget menu";
        CardWidth = 212;
    }

    protected override UIElement BuildCard(Theme theme)
    {
        var stack = new StackPanel();
        stack.Children.Add(Item(theme, "Refresh now", false, () => _ = _usage.RefreshAsync()));
        stack.Children.Add(Item(theme, "Open usage settings", false, FlyoutWindow.OpenUsageSettings));
        stack.Children.Add(Line(theme));
        stack.Children.Add(Item(theme, "Compact", _settings.Compact, () => { _settings.Compact = !_settings.Compact; Save(); }, _canCompact()));
        stack.Children.Add(Item(theme, "Show background", _settings.ShowBackground, () => { _settings.ShowBackground = !_settings.ShowBackground; Save(); }));
        stack.Children.Add(Item(theme, "Terracotta bars", _settings.TerracottaBars, () => { _settings.TerracottaBars = !_settings.TerracottaBars; Save(); }));
        stack.Children.Add(Item(theme, "Start with Windows", StartWithWindows.IsOn, () => StartWithWindows.IsOn = !StartWithWindows.IsOn));
        stack.Children.Add(Line(theme));
        stack.Children.Add(Item(theme, "Quit", false, _quit));
        return Card(theme, stack, new Thickness(6));
    }

    private void Save()
    {
        _settings.Save();
        _settingsChanged();
    }

    private static Border Line(Theme theme) => new() { Height = 1, Background = theme.Line, Margin = new Thickness(10, 5, 10, 5) };

    private Button Item(Theme theme, string text, bool isOn, Action action, bool isEnabled = true)
    {
        var row = new DockPanel();
        if (isOn)
        {
            var check = new Path
            {
                Data = Geometry.Parse("M1.5,6.5 L4.5,9.5 L10.5,2.5"),
                Stroke = theme.Text, StrokeThickness = 1.5, Width = 12, Height = 12, VerticalAlignment = VerticalAlignment.Center,
                StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round,
            };
            DockPanel.SetDock(check, Dock.Right);
            row.Children.Add(check);
        }
        row.Children.Add(new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center });

        var button = FlatButton(theme, row, () => { HideCard(); action(); });
        button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        button.Padding = new Thickness(12, 0, 12, 0);
        button.IsEnabled = isEnabled;
        AutomationProperties.SetName(button, isOn ? $"{text}, on" : text);
        return button;
    }
}
