using System.Windows.Interop;

namespace V1Island;

internal sealed partial class IslandWindow
{
    // A separate visual tree keeps the preview's control references and layout
    // independent. Only the main island registers hooks and starts services.
    internal IslandWindow(IslandWindow source, nint behind)
    {
        (store, countdown, media, audio, system, extras, prefs) =
            (source.store, source.countdown, source.media, source.audio, source.system, source.extras, source.prefs);
        Title = "Предпросмотр V1 Island";
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = ShowActivated = false;
        IsHitTestVisible = false;
        Content = glass;
        glass.Child = layers;
        layers.SizeChanged += (_, _) => AlignViews();
        motion = new IslandMotion(this, glass, behind);
        hwnd = new WindowInteropHelper(this).EnsureHandle();
        Native.MakeClickThrough(hwnd);
    }

    private Track? previewTrack;
    private bool previewTimer;
    internal double PreviewHeight { get; private set; }
    internal IslandSurface PreviewSurface => glass;

    internal void UpdatePreview(IslandWindow source, bool panel, bool rebuild, bool show, Brush accent, bool notifications, bool other)
    {
        var next = notifications ? IslandState.Notification : panel ? IslandState.Dashboard : IslandState.Compact;
        var screen = Display;
        double dpi = Native.ScreenScale(screen);
        rebuild |= sleepDue != source.sleepDue || shutdownWhenDue != source.shutdownWhenDue;
        sleepDue = source.sleepDue;
        sleepStarted = source.sleepStarted;
        shutdownWhenDue = source.shutdownWhenDue;
        double width = panel ? prefs.DashboardWidth : CapsuleWidth;
        double height = panel ? prefs.DashboardHeight : 42 * prefs.CapsuleScale;
        if (notifications) (width, height) = prefs.NoticeSize(!other);
        double zoom = prefs.FitScale(screen, dpi, width, height, next, notifications ? prefs.NoticeMultiplier(!other) : 1);
        double radius = notifications ? 14 : panel ? prefs.Radius : prefs.CapsuleRadius;
        opened = panel;
        page = Page.Dashboard;
        if (!ReferenceEquals(glass.Resources["Accent"], accent)) glass.Resources["Accent"] = accent;
        if (rebuild || state != next || previewTrack != media.Current || previewTimer != (countdown.State != null)
            || shelfFiles != source.shelfFiles)
        {
            state = next;
            previewTrack = media.Current;
            previewTimer = countdown.State != null;
            shelfFiles = source.shelfFiles;
            ResetViewReferences();
            layers.Children.Clear();
            FrameworkElement content;
            if (notifications)
            {
                var notice = other
                    ? new Notice("Звук", "Громкость", "65%", Glyph.Volume, Progress: .65)
                    : new Notice("Музыка", previewTrack?.Title ?? "Название трека",
                        previewTrack?.Artist ?? "Исполнитель", Glyph.Music, Key: "track");
                content = NotificationView(notice);
            }
            else content = panel ? PanelView(0) : CompactWithShelf();
            layers.Children.Add(new Border { Child = content });
        }
        var view = (Border)layers.Children[0];
        if (panel && prefs.AutoTiles)
        {
            UpdateLiveValues();
            WriteWeather();
            height = FitDashboard(view.Child, width, zoom);
        }
        PreviewHeight = height * zoom;
        view.Width = Math.Max(0, width - 2 / zoom);
        view.Height = Math.Max(0, height - 2 / zoom);
        view.RenderTransform = new ScaleTransform(zoom, zoom);
        AlignViews();
        GlassMaterial.Apply(glass, prefs);
        UpdateLiveValues();
        UpdateSleepLabels();
        if (panel) _ = RefreshExtras();
        if (show)
            motion.Move(hwnd, screen.Bounds, dpi, prefs.Horizontal / 100, prefs.Flare,
                width * zoom, height * zoom, radius * zoom, 0, prefs.Transition);
        else Hide();
    }
}

internal sealed class AppearancePreview : DockPanel
{
    private readonly Preferences prefs;
    private readonly IslandWindow source;
    private readonly Window settings;
    private readonly Grid stage = new() { ClipToBounds = true };
    private readonly Border sample;
    private readonly Border mirror = new() { IsHitTestVisible = false, VerticalAlignment = VerticalAlignment.Top };
    private readonly TextBlock dimensions = Ui.Text("", 11, quiet: true);
    private readonly Button compact, dashboard;
    private readonly Brush inactive = Ui.Solid(26, 181, 205, 255);
    private SolidColorBrush accent = new();
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private bool panel, widgets, notifications, other;
    private IslandWindow? desktop;

    internal AppearancePreview(Preferences prefs, Window settings, IslandWindow source)
    {
        (this.prefs, this.settings, this.source) = (prefs, settings, source);
        Margin = new Thickness(0, 0, 0, 10);
        compact = Ui.Button("Капсула", () => Refresh(false));
        dashboard = Ui.Button("Панель", () => Refresh(true));
        var header = Ui.Split(dimensions, Ui.Row(compact, dashboard));
        SetDock(header, Dock.Top);
        Children.Add(header);
        var sky = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, .6) };
        sky.GradientStops.Add(new GradientStop(Color.FromRgb(32, 57, 91), 0));
        sky.GradientStops.Add(new GradientStop(Color.FromRgb(75, 135, 168), .36));
        sky.GradientStops.Add(new GradientStop(Color.FromRgb(109, 87, 155), .68));
        sky.GradientStops.Add(new GradientStop(Color.FromRgb(40, 35, 75), 1));
        sample = new Border { Background = sky, CornerRadius = new CornerRadius(10), Child = stage };
        Children.Add(sample);
        stage.Height = 125;
        stage.Children.Add(mirror);
        stage.SizeChanged += (_, _) => Resize();
        SampleAccent(prefs.Accent);
        timer.Tick += (_, _) => Update(false);
        IsVisibleChanged += (_, _) => Update(true);
        settings.Activated += (_, _) => Update(true);
        settings.Deactivated += (_, _) => Update(false);
        source.IsVisibleChanged += SourceVisibilityChanged;
        settings.Closed += (_, _) =>
        {
            source.IsVisibleChanged -= SourceVisibilityChanged;
            timer.Stop();
            mirror.Background = null;
            desktop?.Close();
            desktop = null;
        };
    }

    private void SourceVisibilityChanged(object sender, DependencyPropertyChangedEventArgs args) => Update(true);

    internal void FitWindow(double height) => stage.Height = Math.Clamp((height - 300) * .55, 62, 180);
    internal void SampleAccent(string hex)
    {
        var color = (Color)ColorConverter.ConvertFromString(hex);
        if (accent.Color == color) return;
        // WPF may freeze the brush once it is shared by preview resources.
        accent = new SolidColorBrush(color);
        if (desktop != null) Update(false);
    }

    internal void ShowSection(bool appearance, bool showWidgets, bool showNotifications)
    {
        widgets = showWidgets;
        notifications = showNotifications;
        sample.Visibility = notifications ? Visibility.Visible : Visibility.Collapsed;
        LastChildFill = notifications;
        other = false;
        compact.Content = notifications ? "Трек" : "Капсула";
        dashboard.Content = notifications ? "Другие" : "Панель";
        System.Windows.Automation.AutomationProperties.SetName(compact, (string)compact.Content);
        System.Windows.Automation.AutomationProperties.SetName(dashboard, (string)dashboard.Content);
        Visibility = appearance || notifications ? Visibility.Visible : Visibility.Collapsed;
        Update(true);
    }

    internal bool PanelSelected => panel;
    internal event Action? PanelChanged;

    internal void Refresh(bool? showPanel = null)
    {
        bool changed = showPanel.HasValue && showPanel.Value != (notifications ? other : panel);
        if (notifications) other = showPanel ?? other;
        else panel = showPanel ?? panel;
        Update(changed || widgets);
        if (changed && !notifications) PanelChanged?.Invoke();
    }

    private void Update(bool rebuild)
    {
        timer.IsEnabled = (IsVisible || widgets) && settings.IsActive;
        if (!timer.IsEnabled)
        {
            desktop?.Hide();
            return;
        }
        if (desktop == null)
        {
            desktop = new IslandWindow(source, new WindowInteropHelper(settings).Handle);
            mirror.Background = new VisualBrush(desktop.PreviewSurface) { Stretch = Stretch.Uniform };
        }
        bool second = notifications ? other : panel;
        compact.Background = second ? inactive : accent;
        dashboard.Background = second ? accent : inactive;
        desktop.UpdatePreview(source, !notifications && (panel || widgets), rebuild, !source.IsVisible, accent, notifications, other);
        Resize();
    }

    private void Resize()
    {
        if (notifications && (stage.ActualWidth <= 0 || stage.ActualHeight <= 0)) return;
        var screen = prefs.Display();
        double width = panel ? prefs.DashboardWidth : source.CapsuleWidth;
        double height = panel ? prefs.DashboardHeight : 42 * prefs.CapsuleScale;
        if (notifications) (width, height) = prefs.NoticeSize(!other);
        double zoom = prefs.FitScale(screen, Native.ScreenScale(screen), width, height,
            notifications ? IslandState.Notification : panel ? IslandState.Dashboard : IslandState.Compact,
            notifications ? prefs.NoticeMultiplier(!other) : 1);
        double shownHeight = panel && !notifications && desktop != null ? desktop.PreviewHeight : height * zoom;
        dimensions.Text = $"{width * zoom:0} × {shownHeight:0} DIP";
        if (!notifications) return;
        double w = width * zoom + 2 * prefs.Flare, h = height * zoom;
        double fit = Math.Min((stage.ActualWidth - 12) / w, (stage.ActualHeight - 6) / h);
        double scale = Math.Max(.01, Math.Min(stage.ActualWidth / 540, fit));
        mirror.Width = w * scale;
        mirror.Height = h * scale;
    }
}
