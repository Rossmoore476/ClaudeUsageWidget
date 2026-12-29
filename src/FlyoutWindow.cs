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
    private readonly UsageService _usage;
    private readonly Settings _settings;

    public FlyoutWindow(UsageService usage, Settings settings)
    {
        _usage = usage;
        _settings = settings;
        Title = "Claude usage";
        Width = 320;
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
        title.Children.Add(new Ellipse { Width = 9, Height = 9, Fill = theme.Dot, VerticalAlignment = VerticalAlignment.Center });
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
