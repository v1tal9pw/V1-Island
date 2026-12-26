using System.Windows.Media.Animation;

namespace V1Island;

internal sealed partial class IslandWindow
{
    // The last child receives the space left by the two toolbars.
    private static DockPanel PageBody(UIElement? header, UIElement body, UIElement? footer = null)
    {
        var panel = new DockPanel();
        if (header != null) { DockPanel.SetDock(header, Dock.Top); panel.Children.Add(header); }
        if (footer != null) { DockPanel.SetDock(footer, Dock.Bottom); panel.Children.Add(footer); }
        panel.Children.Add(body);
        return panel;
    }

    private static Grid Columns(UIElement left, UIElement right, double share = .4)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(share, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1-share, GridUnitType.Star) });
        Grid.SetColumn(right, 2);
        grid.Children.Add(left);
        grid.Children.Add(right);
        return grid;
    }

    private FrameworkElement Emblem(string icon, bool pulse = false)
    {
        var art = new Grid { Width = 108, Height = 96, HorizontalAlignment = HorizontalAlignment.Center };
        for (int i = 0; i < 2; i++)
            art.Children.Add(new Border
            {
                Width = 68, Height = 68, CornerRadius = new CornerRadius(19),
                BorderThickness = new Thickness(1), BorderBrush = Ui.Line,
                Background = i == 0 ? Ui.Paint("TrackFill") : Ui.Paint("CardFill"),
                RenderTransformOrigin = new Point(.5,.5),
                RenderTransform = new RotateTransform(i == 0 ? -16 : 7),
                Margin = i == 0 ? new Thickness(0,0,16,6) : new Thickness(12,6,0,0),
                Child = i == 0 ? null : Ui.Icon(icon,32)
            });
        if (pulse && MotionScale > 0)
            art.BeginAnimation(OpacityProperty, new DoubleAnimation(.58,1,TimeSpan.FromSeconds(2.4 * MotionScale))
                { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever });
        return art;
    }

    private Border EmptyPage(string icon, string title, string hint, FrameworkElement? action = null)
    {
        var detail = Ui.Text(hint,13,quiet:true);
        detail.TextWrapping = TextWrapping.Wrap;
        detail.MaxWidth = 350;
        detail.TextAlignment = TextAlignment.Center;
        var stack = Ui.Stack(Emblem(icon), Ui.Text(title,20,true), detail.WithMargin(new Thickness(0,6,0,16)));
        if (action != null) stack.Children.Add(action);
        foreach (FrameworkElement element in stack.Children) element.HorizontalAlignment = HorizontalAlignment.Center;
        stack.VerticalAlignment = VerticalAlignment.Center;
        stack.Margin = new Thickness(0,16,0,16);
        if (!measuringPages) SlideIn(stack, 10);
        return Ui.Card(stack);
    }
}
