namespace V1Island;

internal sealed class AppearancePreview : DockPanel
{
    private readonly Preferences prefs;
    private readonly IslandSurface sample = new() { IsHitTestVisible = false };
    private readonly Grid stage = new() { ClipToBounds = true };
    private readonly TextBlock dimensions = Ui.Text("", 11, quiet: true);
    private readonly Button compact, dashboard;
    private readonly Brush inactive = Ui.Solid(26, 181, 205, 255);
    private readonly SolidColorBrush accent = new();
    private bool panel;

    internal AppearancePreview(Preferences prefs)
    {
        this.prefs = prefs;
        Margin = new Thickness(0, 0, 0, 10);
        compact = Ui.Button("Капсула", () => Refresh(false));
        dashboard = Ui.Button("Панель", () => Refresh(true));
        var buttons = Ui.Row(compact, dashboard);
        var header = Ui.Split(dimensions, buttons);
        SetDock(header, Dock.Top);
        Children.Add(header);
        var sky = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, .6) };
        sky.GradientStops.Add(new GradientStop(Color.FromRgb(32, 57, 91), 0));
        sky.GradientStops.Add(new GradientStop(Color.FromRgb(75, 135, 168), .36));
        sky.GradientStops.Add(new GradientStop(Color.FromRgb(109, 87, 155), .68));
        sky.GradientStops.Add(new GradientStop(Color.FromRgb(40, 35, 75), 1));
        var frame = new Border { Background = sky, CornerRadius = new CornerRadius(10), Child = stage };
        stage.Height = 125;
        Children.Add(frame);
        stage.SizeChanged += (_, _) => Resize();
        sample.VerticalAlignment = VerticalAlignment.Top;
        sample.HorizontalAlignment = HorizontalAlignment.Center;
        stage.Children.Add(sample);
        SampleAccent(prefs.Accent);
        sample.Child = Capsule();
    }

    internal void FitWindow(double height) => stage.Height = Math.Clamp((height - 300) * .55, 62, 180);

    internal void SampleAccent(string hex) => accent.Color = (Color)ColorConverter.ConvertFromString(hex);

    internal void Refresh(bool? showPanel = null)
    {
        if (showPanel.HasValue && showPanel.Value != panel)
        {
            panel = showPanel.Value;
            sample.Child = panel ? PanelSample() : Capsule();
        }
        compact.Background = panel ? inactive : accent;
        dashboard.Background = panel ? accent : inactive;
        GlassMaterial.Apply(sample, prefs);
        Resize();
    }

    private void Resize()
    {
        if (stage.ActualWidth <= 0 || stage.ActualHeight <= 0) return;
        double w = (panel ? prefs.DashboardWidth : 372 * prefs.CapsuleScale) * prefs.Scale;
        double h = (panel ? prefs.DashboardHeight : 42 * prefs.CapsuleScale) * prefs.Scale;
        double wing = prefs.Flare;
        double radius = (panel ? prefs.Radius : prefs.CapsuleRadius) * prefs.Scale;
        double fit = Math.Min((stage.ActualWidth - 12) / (w + 2 * wing), (stage.ActualHeight - 6) / h);
        double scale = Math.Max(.01, Math.Min(panel ? stage.ActualHeight / 650 : stage.ActualWidth / 540, fit));
        sample.Width = w + 2 * wing;
        sample.Height = h;
        sample.SetShape(wing, wing, radius);
        sample.LayoutTransform = new ScaleTransform(scale, scale);
        ((FrameworkElement)sample.Child).LayoutTransform = new ScaleTransform(prefs.Scale, prefs.Scale);
        dimensions.Text = $"{w:0} × {h:0} DIP";
    }

    private FrameworkElement Capsule()
    {
        var controls = Ui.Row(Ui.Icon(Glyph.Previous), Ui.Icon(Glyph.Pause, 16, accent), Ui.Icon(Glyph.Next), Ui.Icon(Glyph.Note));
        foreach (FrameworkElement icon in controls.Children) icon.Margin = new Thickness(7, 0, 7, 0);
        var row = new DockPanel { Margin = new Thickness(9, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(controls, Dock.Right);
        row.Children.Add(controls);
        row.Children.Add(Ui.Tile(Glyph.Music, accent, 26).WithMargin(new Thickness(0, 0, 9, 0)));
        row.Children.Add(Ui.Text("Сейчас играет", 12, true));
        return row;
    }

    private FrameworkElement PanelSample()
    {
        var grid = new Grid { Margin = new Thickness(16) };
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition());
        grid.RowDefinitions.Add(new RowDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        var title = Ui.Split(Ui.Text("Большая панель", 21, true), Ui.Icon(Glyph.Settings, 20));
        Grid.SetColumnSpan(title, 2);
        grid.Children.Add(title);
        void Card(int column, int row, string label, string glyph, string detail)
        {
            var stack = Ui.Stack(Ui.Split(Ui.Text(label, 22, true), Ui.Icon(glyph, 25, accent)),
                Ui.Text(detail, 18, quiet: true).WithMargin(new Thickness(0, 12, 0, 12)),
                new Border { Height = 7, CornerRadius = new CornerRadius(4), Background = accent, Width = 104, HorizontalAlignment = HorizontalAlignment.Left });
            var card = Ui.Card(stack);
            card.Margin = new Thickness(5, 9, 5, 0);
            Grid.SetRow(card, row);
            Grid.SetColumn(card, column);
            grid.Children.Add(card);
        }
        Card(0, 1, "Музыка", Glyph.Music, "Сейчас играет");
        Card(1, 1, "Звук", Glyph.Volume, "Громкость");
        Card(0, 2, "Таймер", Glyph.Timer, "25 минут");
        Card(1, 2, "Заметки", Glyph.Note, "Быстрая заметка");
        return grid;
    }
}
