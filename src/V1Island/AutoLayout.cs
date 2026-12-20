namespace V1Island;

// Pair similarly sized cards so short widgets do not inherit the height of the player.
internal sealed class AutoTiles : Panel
{
    private readonly List<(UIElement Child, Rect Bounds)> cells = [];
    internal UIElement? Shortcuts { get; set; }

    protected override Size MeasureOverride(Size available)
    {
        cells.Clear();
        const double gap = 11;
        double width = Math.Max(0, (available.Width - gap) / 2);
        var visible = InternalChildren.Cast<UIElement>().Where(x => x.Visibility != Visibility.Collapsed).ToArray();
        foreach (var child in visible) child.Measure(new Size(width, double.PositiveInfinity));
        var ordered = visible.OrderByDescending(x => x.DesiredSize.Height).ToArray();
        // A wide shortcut row can remove several lines of wrapping.
        if (ordered.Length % 2 == 1 && Shortcuts != null && ordered.Contains(Shortcuts))
        {
            double paired = ordered.Where((_, i) => i % 2 == 0).Sum(x => x.DesiredSize.Height);
            var rest = ordered.Where(x => x != Shortcuts).ToArray();
            Shortcuts.Measure(new Size(available.Width, double.PositiveInfinity));
            double wide = Shortcuts.DesiredSize.Height + rest.Where((_, i) => i % 2 == 0).Sum(x => x.DesiredSize.Height);
            if (wide <= paired) ordered = [.. rest, Shortcuts];
            else Shortcuts.Measure(new Size(width, double.PositiveInfinity));
        }
        double y = 0;
        for (int i = 0; i < ordered.Length; i += 2)
        {
            var first = ordered[i];
            bool single = i + 1 == ordered.Length;
            if (single) first.Measure(new Size(available.Width, double.PositiveInfinity));
            double height = first.DesiredSize.Height;
            cells.Add((first, new Rect(0, y, single ? available.Width : width, height)));
            if (!single) cells.Add((ordered[i + 1], new Rect(width + gap, y, width, height)));
            y += height;
        }
        return new Size(available.Width, y);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        foreach (var cell in cells) cell.Child.Arrange(cell.Bounds);
        return finalSize;
    }
}

internal sealed class AutoNavigation : Panel
{
    private readonly List<UIElement[]> rows = [];

    protected override Size MeasureOverride(Size available)
    {
        rows.Clear();
        var buttons = InternalChildren.Cast<UIElement>().Where(x => x.Visibility != Visibility.Collapsed).ToArray();
        foreach (var button in buttons) button.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        double height = 0;
        for (int start = 0; start < buttons.Length;)
        {
            int end = start + 1;
            double used = buttons[start].DesiredSize.Width;
            while (end < buttons.Length && used + buttons[end].DesiredSize.Width <= available.Width)
                used += buttons[end++].DesiredSize.Width;
            // Keep the last button with its neighbours when wrapping.
            if (buttons.Length - end == 1 && end - start >= 3)
                while (end - start > (buttons.Length - start + 1) / 2 &&
                       buttons.Skip(end - 1).Sum(b => b.DesiredSize.Width) <= available.Width) end--;
            var row = buttons[start..end];
            rows.Add(row);
            height += row.Max(b => b.DesiredSize.Height);
            start = end;
        }
        return new Size(available.Width, height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        double y = 0;
        foreach (var row in rows)
        {
            double height = row.Max(b => b.DesiredSize.Height);
            double remaining = finalSize.Width;
            int count = row.Length;
            foreach (var button in row.OrderByDescending(b => b.DesiredSize.Width))
            {
                if (button.DesiredSize.Width <= remaining / count) break;
                remaining -= button.DesiredSize.Width;
                count--;
            }
            double equal = remaining / Math.Max(1, count);
            double x = 0;
            foreach (var button in row)
            {
                double width = Math.Max(equal, button.DesiredSize.Width);
                button.Arrange(new Rect(x, y, width, height));
                x += width;
            }
            y += height;
        }
        return finalSize;
    }
}

internal sealed partial class IslandWindow
{
    private double FitDashboard(UIElement content, double width, double zoom)
    {
        double border = 2 / zoom;
        content.Measure(new Size(width - border, prefs.DashboardHeight - border));
        return Math.Min(prefs.DashboardHeight, Math.Ceiling(content.DesiredSize.Height + border));
    }

    private void ResizeDashboard()
    {
        if (state != IslandState.Dashboard || !prefs.AutoTiles || tileEditor != null ||
            layers.Children.OfType<Border>().LastOrDefault() is not { Child: { } content } view) return;
        var zoom = ((ScaleTransform)view.RenderTransform).ScaleX;
        double height = FitDashboard(content, prefs.DashboardWidth, zoom);
        if (Math.Abs(view.Height + 2 / zoom - height) < .5) return;
        view.Height = height - 2 / zoom;
        var screen = Display;
        motion.Move(hwnd, screen.Bounds, Native.ScreenScale(screen), prefs.Horizontal / 100, prefs.Flare,
            prefs.DashboardWidth * zoom, height * zoom, prefs.Radius * zoom, 160 * MotionScale, prefs.Transition);
    }
}
