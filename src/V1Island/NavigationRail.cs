using System.Windows.Media.Animation;
namespace V1Island;

internal sealed partial class IslandWindow
{
    internal static readonly (Page Page, string Name, string Icon)[] Tabs =
    [
        (Page.Home,"Домой",Glyph.Home), (Page.Control,"Управление","\uE9E9"),
        (Page.Player,"Музыка",Glyph.Music), (Page.Audio,"Микшер",Glyph.Volume),
        (Page.Performance,"Мониторинг",Glyph.Monitor), (Page.Timer,"Таймер",Glyph.Timer),
        (Page.Buffer,"Буфер","\uE77F"), (Page.Notes,"Заметки",Glyph.Note),
        (Page.Writer,"Машинка",Glyph.Keyboard), (Page.Files,"Файлы","\uE8B7"),
        (Page.Actions,"Действия","\uE945"), (Page.Dashboard,"Виджеты",Glyph.Grid),
        (Page.Studio,"OBS",Glyph.Camera)
    ];

    internal static IEnumerable<(Page Page,string Name,string Icon)> SortedTabs(Preferences options) =>
        Tabs.OrderBy(t => options.BarOrder.IndexOf(t.Page) is int i && i >= 0 ? i : int.MaxValue);

    private readonly Border rail = new()
    {
        VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Center,
        Visibility = Visibility.Collapsed,
        RenderTransform = new TranslateTransform(), ClipToBounds = true
    };
    private double railZoom, railWidth;
    private double? previousX;
    private Border? sleepRailDot;


    private void HideRail()
    {
        rail.Visibility = Visibility.Collapsed;
        glass.Margin = new Thickness();
        previousX = null;
        sleepRailDot = null;
    }

    internal int PositionRail(double width, double height, double reveal, double dpi)
    {
        if (rail.Visibility != Visibility.Visible) return 0;
        double bottom = height * reveal;
        rail.Width = Math.Min(railWidth, width * .92);
        ((TranslateTransform)rail.RenderTransform).Y = bottom + 9 * railZoom;
        rail.Opacity = Math.Clamp((reveal - .72) / .28, 0, 1) * Math.Clamp((height / railZoom - 85) / 110, 0, 1);
        rail.IsHitTestVisible = rail.Opacity > .5;
        return (int)Math.Ceiling(50 * railZoom * dpi);
    }

    private void ShowRail(double width, double zoom, bool switching)
    {
        rail.Background = Ui.Paint("RailFill");
        rail.BorderBrush = Ui.Line;
        rail.BorderThickness = new Thickness(1);
        railZoom = zoom;
        railWidth = width * .92 * zoom;
        rail.Height = 40 * zoom;
        rail.CornerRadius = new CornerRadius(20 * zoom);
        glass.Margin = new Thickness(0,0,0,50 * zoom);
        rail.Visibility = Visibility.Visible;
        var row = new StackPanel { Orientation = Orientation.Horizontal, Height = 32 };
        row.Resources["ButtonRadius"] = new CornerRadius(16);
        row.Resources["HoverRadius"] = new CornerRadius(15);
        row.Resources["ButtonFill"] = Brushes.Transparent;
        var tabs = SortedTabs(prefs).Where(t => !prefs.HiddenButtons.Contains(t.Page) || t.Page == Page.Dashboard).ToArray();
        int count = tabs.Length + prefs.PinnedActions.Count + 2;
        // The title has a dedicated slot. Changing its length never moves the hit targets.
        const double titleWidth = 94;
        double cell = prefs.AutoNavigation ? Math.Clamp((width * .92 - titleWidth - 16) / count, 28, 48) : 34;
        var group = new Grid();
        string caption = page == Page.Room ? "Комната" : page == Page.Receive ? "Приём" : Tabs.FirstOrDefault(t => t.Page == page).Name
            ?? Labels.ClickDestinations.FirstOrDefault(t => t.Page == page).Label ?? "";
        var title = Ui.Text(caption,12,true);
        title.HorizontalAlignment = HorizontalAlignment.Center;
        row.Children.Add(new Border { Width = titleWidth, Child = title, BorderBrush = Ui.Line,
            BorderThickness = new Thickness(0,0,1,0), Margin = new Thickness(0,6,4,6) });
        double x = titleWidth + 4;
        void Add(Button b, double size)
        {
            b.Margin = new Thickness();
            b.Width = size;
            b.Padding = new Thickness();
            b.BorderBrush = Brushes.Transparent;
            row.Children.Add(b);
            x += size;
        }
        bool selected = false;
        void MarkSelected(Button b)
        {
            if (selected) return;
            selected = true;
            double size = Math.Min(32,cell);
            double markerX = x + (cell - size) / 2;
            var move = new TranslateTransform();
            var highlight = new Border { Background = Ui.Paint("SelectionFill"), BorderBrush = Ui.Paint("SelectionEdge"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(16),
                Width = size, Height = size, HorizontalAlignment = HorizontalAlignment.Left,
                Margin = new Thickness(markerX,0,0,0), RenderTransform = move, IsHitTestVisible = false };
            group.Children.Add(highlight);
            if (b.Content is TextBlock icon) { icon.FontSize = 16; icon.Foreground = Ui.AccentInk; }
            if (switching && MotionScale > 0 && previousX is double old)
            {
                var time = TimeSpan.FromMilliseconds(245 * MotionScale);
                move.BeginAnimation(TranslateTransform.XProperty,new DoubleAnimation(old-markerX,0,time)
                    { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
                title.BeginAnimation(OpacityProperty,new DoubleAnimation(.35,1,time));
            }
            previousX = markerX;
        }
        foreach (var t in tabs)
        {
            bool active = t.Page == page;
            var b = Ui.Button(t.Name, () =>
            {
                if (active && t.Page == Page.Dashboard) return;
                Open(active ? Page.Dashboard : t.Page);
            }, t.Icon);
            if (active) MarkSelected(b);
            Add(b,cell);
        }
        sleepRailDot = null;
        foreach (var (action,_) in Labels.QuickActions)
            if (prefs.PinnedActions.Contains(action))
            {
                var b = QuickButton(action,true);
                if (b.Content is string label)
                {
                    b.ToolTip = label;
                    b.Content = Ui.Icon(action switch { QuickAction.Favorites => "", QuickAction.Sleep => "",
                        QuickAction.Performance => Glyph.Monitor, QuickAction.Capture => Glyph.Camera, _ => "" });
                }
                if (action == QuickAction.Quiet && prefs.DoNotDisturb) Ui.Primary(b);
                if (action == QuickAction.Quiet) b.Content = Ui.Icon("\uE7ED", 15,
                    prefs.DoNotDisturb ? Ui.Paint("OnAccent") : Ui.Ink);
                if (QuickPage(action) == page) MarkSelected(b);
                if (action == QuickAction.Sleep && b.Content is TextBlock moon)
                {
                    b.Content = null;
                    sleepRailDot = new Border
                    {
                        Width = 5, Height = 5, CornerRadius = new CornerRadius(3), Background = Ui.Ink,
                        HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
                        Visibility = sleepDue.HasValue ? Visibility.Visible : Visibility.Hidden
                    };
                    b.Content = new Grid { Width = 21, Height = 21, Children = { moon, sleepRailDot } };
                }
                Add(b,cell);
            }
        if (!selected)
        {
            previousX = null;
            title.Foreground = Ui.AccentInk;
            if (page == Page.Sleep) title.Text = "☾  Таймер сна";
        }
        Add(SettingsButton(),cell);
        Add(Ui.Button("Свернуть",Collapse,Glyph.Close),cell);
        group.Children.Add(row);
        rail.Child = new Viewbox { Child = group, StretchDirection = StretchDirection.DownOnly,
            Margin = new Thickness(6,3,6,3), LayoutTransform = new ScaleTransform(zoom,zoom) };
    }
    private Button SettingsButton()
    {
        var button = Ui.Button("Настройки", OpenSettings, Glyph.Settings);
        var icon = (TextBlock)button.Content;
        button.Content = null;
        icon.HorizontalAlignment = HorizontalAlignment.Center;
        var dot = UpdateDot();
        dot.HorizontalAlignment = HorizontalAlignment.Right;
        dot.VerticalAlignment = VerticalAlignment.Top;
        button.Content = new Grid { Width = 22, Height = 22, Children = { icon, dot } };
        return button;
    }

    internal Border UpdateDot()
    {
        var dot = new Border
        {
            Width = 9, Height = 9, CornerRadius = new CornerRadius(5),
            Background = Ui.Solid(255, 249, 57, 68), IsHitTestVisible = false,
            BorderThickness = new Thickness(1)
        };
        dot.SetResourceReference(Border.BorderBrushProperty, "CardFill");
        dot.SetBinding(VisibilityProperty, new System.Windows.Data.Binding(nameof(UpdateCheck.Indicator)) { Source = Updates });
        return dot;
    }
}
