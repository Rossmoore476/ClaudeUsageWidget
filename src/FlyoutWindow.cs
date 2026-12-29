using System.Diagnostics;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace ClaudeUsageWidget;

/// <summary>The card that opens when you click the widget: every limit, when it resets, and a refresh button.</summary>
public sealed class FlyoutWindow : CardWindow
{
    // The Claude logo, drawn in a 100 x 100 box.
    private static readonly Geometry Logo = Geometry.Parse("m19.6 66.5 19.7-11 .3-1-.3-.5h-1l-3.3-.2-11.2-.3L14 53l-9.5-.5-2.4-.5L0 49l.2-1.5 2-1.3 2.9.2 6.3.5 9.5.6 6.9.4L38 49.1h1.6l.2-.7-.5-.4-.4-.4L29 41l-10.6-7-5.6-4.1-3-2-1.5-2-.6-4.2 2.7-3 3.7.3.9.2 3.7 2.9 8 6.1L37 36l1.5 1.2.6-.4.1-.3-.7-1.1L33 25l-6-10.4-2.7-4.3-.7-2.6c-.3-1-.4-2-.4-3l3-4.2L28 0l4.2.6L33.8 2l2.6 6 4.1 9.3L47 29.9l2 3.8 1 3.4.3 1h.7v-.5l.5-7.2 1-8.7 1-11.2.3-3.2 1.6-3.8 3-2L61 2.6l2 2.9-.3 1.8-1.1 7.7L59 27.1l-1.5 8.2h.9l1-1.1 4.1-5.4 6.9-8.6 3-3.5L77 13l2.3-1.8h4.3l3.1 4.7-1.4 4.9-4.4 5.6-3.7 4.7-5.3 7.1-3.2 5.7.3.4h.7l12-2.6 6.4-1.1 7.6-1.3 3.5 1.6.4 1.6-1.4 3.4-8.2 2-9.6 2-14.3 3.3-.2.1.2.3 6.4.6 2.8.2h6.8l12.6 1 3.3 2 1.9 2.7-.3 2-5.1 2.6-6.8-1.6-16-3.8-5.4-1.3h-.8v.4l4.6 4.5 8.3 7.5L89 80.1l.5 2.4-1.3 2-1.4-.2-9.2-7-3.6-3-8-6.8h-.5v.7l1.8 2.7 9.8 14.7.5 4.5-.7 1.4-2.6 1-2.7-.6-5.8-8-6-9-4.7-8.2-.5.4-2.9 30.2-1.3 1.5-3 1.2-2.5-2-1.4-3 1.4-6.2 1.6-8 1.3-6.4 1.2-7.9.7-2.6v-.2H49L43 72l-9 12.3-7.2 7.6-1.7.7-3-1.5.3-2.8L24 86l10-12.8 6-7.9 4-4.6-.1-.5h-.3L17.2 77.4l-4.7.6-2-2 .2-3 1-1 8-5.5Z");

    private readonly UsageService _usage;
    private readonly Settings _settings;

    public FlyoutWindow(UsageService usage, Settings settings)
    {
        _usage = usage;
        _settings = settings;
        Title = "Claude usage";
        CardWidth = 320;
        IsFlyout = true;
        _usage.Changed += Rebuild;
    }

    private void Rebuild()
    {
        if (!IsVisible) return;
        var hadFocus = IsKeyboardFocusWithin;
        Build();
        if (hadFocus) Focus();
    }

    protected override UIElement BuildCard(Theme theme)
    {
        var now = DateTimeOffset.Now;
        var stack = new StackPanel();
        stack.Children.Add(Header(theme, now));

        var showNumbers = _usage.Snapshot is not null && _usage.Status is UsageStatus.Ok or UsageStatus.Stale;
        if (showNumbers)
        {
            var first = true;
            foreach (var limit in _usage.Snapshot!.Limits)
            {
                var row = Row(limit, theme, now, _usage.Status == UsageStatus.Stale);
                row.Margin = new Thickness(0, first ? 10 : 14, 0, 0);
                stack.Children.Add(row);
                first = false;
            }
        }
        else stack.Children.Add(new TextBlock { Text = Explain(), TextWrapping = TextWrapping.Wrap, LineHeight = 19, Margin = new Thickness(0, 10, 0, 0) });

        if (showNumbers && _usage.LastCheckFailed && !_usage.IsRefreshing)
            stack.Children.Add(new TextBlock { Text = _usage.Error ?? "The last check didn't work.", Foreground = theme.Muted, FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 12, 0, 0) });

        stack.Children.Add(new Border { Height = 1, Background = theme.Line, Margin = new Thickness(0, 14, 0, 4) });
        stack.Children.Add(SettingsLink(theme));

        return Card(theme, stack, new Thickness(18, 12, 18, 8));
    }

    private string Explain() => _usage.Status switch
    {
        UsageStatus.Loading => "Asking Claude Code for your usage…",
        UsageStatus.NotInstalled => _settings.ClaudePath is null
            ? "This widget gets its numbers from Claude Code, and it isn't installed on this PC. Install it, sign in, then refresh."
            : $"There's no Claude Code at the path in settings.json:\n{_settings.ClaudePath}",
        UsageStatus.NoPlanLimits => "Claude Code didn't report any plan limits. Open a terminal, run claude, and use /login to sign in with your Claude plan. Then refresh.",
        _ => _usage.Error ?? "Couldn't get your usage.",
    };

    private DockPanel Header(Theme theme, DateTimeOffset now)
    {
        var refresh = FlatButton(theme, new Path
        {
            Data = Geometry.Parse("M13.5,8 A5.5,5.5 0 1 1 11.8,4 M13.6,1.8 V4.8 H10.6"),
            Stroke = theme.Muted, StrokeThickness = 1.4, Width = 16, Height = 16,
            StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
        }, () => _ = _usage.RefreshAsync());
        refresh.Width = 32;
        refresh.Margin = new Thickness(2, 0, -8, 0);
        refresh.IsEnabled = !_usage.IsRefreshing;
        AutomationProperties.SetName(refresh, "Refresh");
        DockPanel.SetDock(refresh, Dock.Right);

        var updated = new TextBlock { Text = Updated(now), FontSize = 12, Foreground = theme.Muted, VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(updated, Dock.Right);

        var title = new StackPanel { Orientation = Orientation.Horizontal };
        title.Children.Add(new Path { Data = Logo, Stretch = Stretch.Uniform, Width = 16, Height = 16, Fill = theme.Dot, VerticalAlignment = VerticalAlignment.Center });
        title.Children.Add(new TextBlock { Text = "Claude usage", FontFamily = new FontFamily("Source Serif 4, Georgia"), FontSize = 16, Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });

        var header = new DockPanel { Height = 32 };
        header.Children.Add(refresh);
        header.Children.Add(updated);
        header.Children.Add(title);
        return header;
    }

    private string Updated(DateTimeOffset now)
    {
        if (_usage.IsRefreshing) return "Updating…";
        if (_usage.Snapshot is not { } snapshot) return "";
        var age = now - snapshot.FetchedAt;
        if (age < TimeSpan.FromMinutes(1)) return "Updated now";
        return age < TimeSpan.FromHours(1) ? $"Updated {(int)age.TotalMinutes}m ago" : age < TimeSpan.FromDays(1) ? $"Updated {(int)age.TotalHours}h ago" : $"Updated {(int)age.TotalDays}d ago";
    }

    private StackPanel Row(UsageLimit limit, Theme theme, DateTimeOffset now, bool stale)
    {
        var value = new TextBlock { Foreground = theme.Muted };
        value.Inlines.Add($"{limit.LongReset(now)} · ");
        value.Inlines.Add(new System.Windows.Documents.Run($"{Math.Round(limit.Percent)}%") { FontWeight = FontWeights.SemiBold, Foreground = stale ? theme.Muted : theme.Number(limit.Percent) });
        DockPanel.SetDock(value, Dock.Right);

        var labels = new DockPanel();
        labels.Children.Add(value);
        labels.Children.Add(new TextBlock { Text = limit.LongLabel, TextTrimming = TextTrimming.CharacterEllipsis });

        var bar = new Grid { Height = 4, Margin = new Thickness(0, 6, 0, 0) };
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(limit.Percent, GridUnitType.Star) });
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(100 - limit.Percent, GridUnitType.Star) });
        var track = new Border { Background = theme.Track, CornerRadius = new CornerRadius(2) };
        Grid.SetColumnSpan(track, 2);
        bar.Children.Add(track);
        bar.Children.Add(new Border { Background = stale ? theme.Muted : theme.Bar(limit.Percent, _settings.TerracottaBars), CornerRadius = new CornerRadius(2) });

        var row = new StackPanel();
        row.Children.Add(labels);
        row.Children.Add(bar);
        return row;
    }

    private Button SettingsLink(Theme theme)
    {
        var content = new DockPanel { LastChildFill = true };
        var arrow = new Path
        {
            Data = Geometry.Parse("M3.5,2.5 H9.5 V8.5 M9.2,2.8 L2.5,9.5"),
            Stroke = theme.Text, StrokeThickness = 1.4, Width = 12, Height = 12, VerticalAlignment = VerticalAlignment.Center,
            StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
        };
        DockPanel.SetDock(arrow, Dock.Right);
        content.Children.Add(arrow);
        content.Children.Add(new TextBlock { Text = "Open usage settings", VerticalAlignment = VerticalAlignment.Center });

        var button = FlatButton(theme, content, () => { OpenUsageSettings(); HideCard(); });
        button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        button.Margin = new Thickness(-8, 0, -8, 0);
        button.Padding = new Thickness(8, 0, 8, 0);
        AutomationProperties.SetName(button, "Open usage settings");
        return button;
    }

    public static void OpenUsageSettings()
    {
        try { Process.Start(new ProcessStartInfo("https://claude.ai/settings/usage") { UseShellExecute = true })?.Dispose(); }
        catch (Exception ex) { Log.Write(ex.Message); }
    }
}
