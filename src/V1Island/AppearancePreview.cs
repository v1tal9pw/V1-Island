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
        Updates = source.Updates;
        Title = "Предпросмотр V1 Island";
        SetResourceReference(ForegroundProperty,"Ink");
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = ShowActivated = false;
        IsHitTestVisible = false;
        Content = new Grid { Children = { glass, rail } };
        glass.Child = layers;
        layers.SizeChanged += (_, _) => AlignViews();
        motion = new IslandMotion(this, glass, behind);
        hwnd = new WindowInteropHelper(this).EnsureHandle();
        Native.MakeClickThrough(hwnd);
    }

    private (double Width, double Limit, double Zoom)? previewLayout;
    private double measuredHeight, sharedWidth, sharedZoom;
    private Track? previewTrack;
    private bool previewTimer;
    internal double PreviewWidth { get; private set; }
    internal double PreviewHeight { get; private set; }
    internal IslandSurface PreviewSurface => glass;

    internal void UpdatePreview(IslandWindow source, bool panel, bool rebuild, bool show, bool notifications, bool other)
    {
        var next = notifications ? IslandState.Notification : panel ? IslandState.Dashboard : IslandState.Compact;
        var screen = Display;
        double dpi = Native.ScreenScale(screen);
        rebuild |= sleepDue != source.sleepDue || shutdownWhenDue != source.shutdownWhenDue;
        sleepDue = source.sleepDue;
        sleepStarted = source.sleepStarted;
        shutdownWhenDue = source.shutdownWhenDue;
        double width = panel ? prefs.DashboardWidth : CapsuleWidth;
        double height = panel ? prefs.DashboardHeight : 38 * prefs.CapsuleScale;
        if (notifications) (width, height) = prefs.NoticeSize(!other);
        if (panel && !notifications && prefs.FixedPanel)
        {
            if (rebuild || sharedHeight == null || sharedWidth != width || sharedZoom != prefs.ScaleFor(next))
            {
                sharedWidth = width;
                sharedZoom = prefs.ScaleFor(next);
                sharedHeight = SharedPanelHeight(width, sharedZoom);
                rebuild = true;
            }
            height = sharedHeight.Value;
        }
        else sharedHeight = null;
        double zoom = prefs.FitScale(screen, dpi, width, height + (panel && !notifications ? 50 : 0), next, notifications ? prefs.NoticeMultiplier(!other) : 1);
        double radius = notifications ? prefs.NotificationRadius(!other) : panel ? prefs.Radius : prefs.CapsuleRadius;
        opened = panel;
        page = Page.Dashboard;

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
        if (panel && prefs.AutoTiles && !prefs.FixedPanel)
        {
            UpdateLiveValues();
            WriteWeather();
            var layout = (width, prefs.DashboardHeight, zoom);
            if (rebuild || previewLayout != layout)
            {
                measuredHeight = FitDashboard(view.Child, width, zoom);
                previewLayout = layout;
            }
            height = measuredHeight;
        }
        else previewLayout = null;
        if (panel && !notifications)
        {
            if (rebuild || rail.Visibility != Visibility.Visible || railZoom != zoom || railWidth != width * .92 * zoom)
                ShowRail(width, zoom, false);
        }
        else HideRail();
        PreviewWidth = width * zoom;
        PreviewHeight = (height + (panel && !notifications ? 50 : 0)) * zoom;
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

internal enum AppearanceTab { Capsule, Panel, Track, Notices }

internal sealed class AppearancePreview : DockPanel
{
    private readonly Preferences prefs;
    private readonly IslandWindow source;
    private readonly Window settings;
    private readonly Grid stage = new() { ClipToBounds = true };
    private readonly Border sample;
    private readonly Border mirror = new() { IsHitTestVisible = false, VerticalAlignment = VerticalAlignment.Top };
    private readonly TextBlock dimensions = Ui.Text("", 11, quiet: true);
    private readonly Button[] tabs;


    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(1) };
    internal AppearanceTab Tab { get; set; }
    internal event Action<AppearanceTab>? TabChanged;
    private bool widgets;
    private bool PanelSelected => Tab == AppearanceTab.Panel;
    private bool Notifications => Tab is AppearanceTab.Track or AppearanceTab.Notices;
    private bool Other => Tab == AppearanceTab.Notices;
    private IslandWindow? desktop;

    internal AppearancePreview(Preferences prefs, Window settings, IslandWindow source)
    {
        (this.prefs, this.settings, this.source) = (prefs, settings, source);
        Margin = new Thickness(0, 0, 0, 10);
        string[] labels = ["Капсула", "Панель", "Играет сейчас", "Уведомления"];
        tabs = labels.Select((label, index) => Ui.Button(label, () =>
        {
            if (Tab != (AppearanceTab)index) TabChanged?.Invoke((AppearanceTab)index);
        })).ToArray();
        var navigation = new AutoNavigation();
        foreach (var tab in tabs)
        {
            tab.Padding = new Thickness(7, 4, 7, 4);
            tab.Margin = new Thickness(0, 0, 4, 4);
            navigation.Children.Add(tab);
        }
        var header = Ui.Stack(navigation, dimensions.WithMargin(new Thickness(1, 1, 0, 6)));
        SetDock(header, Dock.Top);
        Children.Add(header);
        var sky = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, .6) };
        sky.GradientStops.Add(new GradientStop(Color.FromRgb(56,56,60), 0));
        sky.GradientStops.Add(new GradientStop(Color.FromRgb(140,140,146), .36));
        sky.GradientStops.Add(new GradientStop(Color.FromRgb(104,104,108), .68));
        sky.GradientStops.Add(new GradientStop(Color.FromRgb(65,65,68), 1));
        sample = new Border { Background = sky, CornerRadius = new CornerRadius(10), Child = stage };
        Children.Add(sample);
        stage.Height = 125;
        stage.Children.Add(mirror);
        stage.SizeChanged += (_, _) => Resize();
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
    internal void ShowSection(bool appearance, bool showWidgets)
    {
        widgets = showWidgets;
        sample.Visibility = Notifications ? Visibility.Visible : Visibility.Collapsed;
        LastChildFill = Notifications;
        Visibility = appearance ? Visibility.Visible : Visibility.Collapsed;
        Update(true);
    }

    internal void Refresh(bool rebuild = false) => Update(rebuild || widgets);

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
        for (int i = 0; i < tabs.Length; i++)
        {
            tabs[i].Background = (int)Tab == i ? Ui.Accent : Ui.Paint("ButtonFill");
            tabs[i].Foreground = (int)Tab == i ? Ui.Paint("OnAccent") : Ui.Ink;
        }
        desktop.UpdatePreview(source, PanelSelected || widgets, rebuild, !source.IsVisible,
            !widgets && Notifications, Other);
        Resize();
    }

    private void Resize()
    {
        bool notifications = !widgets && Notifications;
        bool other = Other;
        bool panel = PanelSelected || widgets;
        if (notifications && (stage.ActualWidth <= 0 || stage.ActualHeight <= 0)) return;
        var screen = prefs.Display();
        double width = panel ? prefs.DashboardWidth : source.CapsuleWidth;
        double height = panel ? prefs.DashboardHeight : 38 * prefs.CapsuleScale;
        if (notifications) (width, height) = prefs.NoticeSize(!other);
        double zoom = prefs.FitScale(screen, Native.ScreenScale(screen), width, height + (panel && !notifications ? 50 : 0),
            notifications ? IslandState.Notification : panel ? IslandState.Dashboard : IslandState.Compact,
            notifications ? prefs.NoticeMultiplier(!other) : 1);
        double shownHeight = panel && !notifications && desktop != null ? desktop.PreviewHeight : height * zoom;
        double shownWidth = panel && !notifications && desktop != null ? desktop.PreviewWidth : width * zoom;
        dimensions.Text = $"{shownWidth:0} × {shownHeight:0} DIP";
        if (!notifications) return;
        double w = width * zoom + 2 * prefs.Flare, h = height * zoom;
        double fit = Math.Min((stage.ActualWidth - 12) / w, (stage.ActualHeight - 6) / h);
        double scale = Math.Max(.01, Math.Min(stage.ActualWidth / 540, fit));
        mirror.Width = w * scale;
        mirror.Height = h * scale;
    }
}
