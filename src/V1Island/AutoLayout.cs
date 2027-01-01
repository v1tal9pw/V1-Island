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
        // On wide layouts distribute large cards first, keeping the next
        // free space available for shorter widgets.
        if (available.Width >= 840 && visible.Length >= 6)
        {
            double column = (available.Width - gap * 2) / 3;
            var heights = new double[3];
            foreach (var child in visible) child.Measure(new Size(column, double.PositiveInfinity));
            foreach (var child in visible.OrderByDescending(x => x.DesiredSize.Height))
            {
                int index = Array.IndexOf(heights, heights.Min());
                double h = child.DesiredSize.Height;
                cells.Add((child, new Rect(index * (column + gap), heights[index], column, h)));
                heights[index] += h;
            }
            return new Size(available.Width, heights.Max());
        }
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

// Measure at the actual panel width first. When space is tight, give wrapping
// controls the full logical width of the scaled view, including hit testing.
internal sealed class FitContent : Decorator
{
    private readonly ScaleTransform scale = new();
    private double factor = 1;

    internal FitContent(UIElement content)
    {
        Child = new Border { Child = content, RenderTransform = scale };
    }

    protected override Size MeasureOverride(Size available)
    {
        Child.Measure(new Size(available.Width, double.PositiveInfinity));
        double height = Child.DesiredSize.Height;
        factor = height > available.Height && available.Height > 0 ? available.Height / height : 1;
        if (factor < 1)
        {
            // Wider layouts often need fewer lines. Find the largest fitting scale.
            double upper = 1;
            for (int i = 0; i < 5 && upper - factor > .01; i++)
            {
                double candidate = (factor + upper) / 2;
                Child.Measure(new Size(available.Width / candidate, double.PositiveInfinity));
                if (Child.DesiredSize.Height * candidate <= available.Height) factor = candidate;
                else upper = candidate;
            }
            Child.Measure(new Size(available.Width / factor, double.PositiveInfinity));
        }
        return new Size(available.Width, Math.Min(height, available.Height));
    }

    protected override Size ArrangeOverride(Size size)
    {
        if (size.Height <= 0 || size.Width <= 0) return size;
        double zoom = Math.Min(factor, size.Height / Math.Max(1, Child.DesiredSize.Height));
        scale.ScaleX = scale.ScaleY = zoom;
        Child.Arrange(new Rect(0, 0, size.Width / zoom, size.Height / zoom));
        return size;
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
    private double? sharedHeight;
    private bool measuringPages;

    private double PreferredHeight(Page section) => section switch
    {
        Page.Home when !prefs.ClassicHome => prefs.ShowDock ? 260 : 204,
        Page.Writer => 380,
        Page.Player => 450,
        Page.Control => 280,
        Page.Actions => 410,
        _ => 410
    };

    // Only measure content-driven pages. Scrollable lists, editors and external
    // integrations contribute their viewport, without opening files, clipboard or OBS.
    private double SharedPanelHeight(double width, double zoom)
    {
        double border = 2 / zoom;
        double tallest = 0;
        var original = page;
        measuringPages = true;
        try
        {
            foreach (var section in Enum.GetValues<Page>())
            {
                if (section is Page.Actions or Page.Audio or Page.Files or Page.Timer or Page.Writer or Page.Buffer or Page.Studio or Page.Receive or Page.Room
                    || section == Page.Home && !prefs.ClassicHome)
                {
                    tallest = Math.Max(tallest, PreferredHeight(section));
                    continue;
                }
                page = section;
                ResetViewReferences();
                var content = PanelView(0);
                UpdateLiveValues();
                WriteWeather();
                content.Measure(new Size(width - border, double.PositiveInfinity));
                tallest = Math.Max(tallest, Math.Ceiling(content.DesiredSize.Height + border));
            }
            var display = Display;
            double room = (display.WorkingArea.Height / Native.ScreenScale(display) - 12) / zoom - 50;
            return Math.Min(tallest, Math.Max(PreferredHeight(Page.Files), Math.Floor(room)));
        }
        finally
        {
            page = original;
            measuringPages = false;
            ResetViewReferences();
        }
    }

    // Size once on entry. FitContent handles later changes within the same viewport.
    private double FitDashboard(UIElement content, double width, double zoom)
    {
        double border = 2 / zoom;
        content.Measure(new Size(width - border, prefs.DashboardHeight - border));
        return Math.Min(prefs.DashboardHeight, Math.Ceiling(content.DesiredSize.Height + border));
    }
}
