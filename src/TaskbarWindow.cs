using System.Windows;
using System.Windows.Media;
using Deskband11Lib.Core;
using Deskband11Lib.Wpf;

namespace ClaudeUsageWidget;

/// <summary>The see-through window that Deskband11Lib places inside the taskbar.</summary>
public sealed class TaskbarWindow : Window
{
    public TaskbarWindow()
    {
        Title = "Claude usage widget";
        Width = UsageStrip.PreferredLength;
        Height = 48;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        ShowActivated = false;
        Content = Strip;

        Host = new TaskbarContentHost(this, Strip, _options);
        Host.TaskbarEdgeChanged += (_, _) =>
        {
            Strip.IsVertical = Host.IsTaskbarVertical;
            Strip.InvalidateVisual();
        };
    }

    private readonly TaskbarContentHostOptions _options = new()
    {
        PreferredWidth = UsageStrip.PreferredLength,
        PreferredHeight = double.MaxValue, // The taskbar's full thickness. A vertical one with button labels is wide.
        Placement = TaskbarContentPlacement.BeforeNotificationArea,
    };

    /// <summary>Whether the widget glides to its new place when the room on the taskbar changes, or is there at once.</summary>
    public bool Glides { set => _options.AnimateLayoutChanges = value; }

    public UsageStrip Strip { get; } = new();

    public TaskbarContentHost Host { get; }

    protected override void OnClosed(EventArgs e)
    {
        Host.Dispose();
        base.OnClosed(e);
    }
}
