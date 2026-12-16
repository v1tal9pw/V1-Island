using System.Diagnostics;
using System.Windows.Interop;
using System.Windows.Media.Animation;
using Microsoft.Win32;

namespace V1Island;

internal enum IslandState { Idle, Compact, Notification, Expanded, Dashboard }
internal enum Page { Home, Player, Timer, Notes, Audio, Files, Dashboard }

internal sealed partial class IslandWindow : Window
{
    private readonly Store store;
    private readonly Countdown countdown;
    private readonly MediaService media;
    private readonly AudioService audio;
    private readonly SystemService system;
    private readonly Extras extras;
    private readonly DispatcherTimer pointer = new(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(50) };
    private readonly DispatcherTimer maintenance = new(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(1) };
    private readonly DispatcherTimer live = new(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(1) };
    private readonly DispatcherTimer expiration = new(DispatcherPriority.Background);
    private readonly IslandSurface glass = new();
    private readonly Canvas layers = new();
    private readonly List<(Notice Notice, DateTime Until)> queue = [];
    private readonly Dictionary<string, (Notice Notice, DateTime Until)> recent = [];
    private readonly IslandMotion motion;
    private readonly Preferences prefs;
    private nint hwnd, usb;
    private bool opened, hiddenByGame, expandedHover, stopping, hotkeyRegistered, revealRequiresExit;
    private long? enteredEdge, leftPreview;
    private System.Drawing.Rectangle revealZone, dropZone;
    private const int DropWidth = 420, DropHeight = 132;
    private bool dropPreview, dragFromOutside;
    private IslandState state;
    private Page page = Page.Home;
    private Notice? activeNotice;
    private SettingsWindow? settings;
    private string? noticeFeedback;
    private TimeSpan nextTelemetry;
    private bool checkingExtras;
    private double MotionScale => SystemParameters.ClientAreaAnimation ? prefs.Motion : 0;

    public IslandWindow(Store store, Countdown countdown, MediaService media, AudioService audio, SystemService system, Extras extras)
    {
        (this.store, this.countdown, this.media, this.audio, this.system, this.extras) = (store, countdown, media, audio, system, extras);
        prefs = store.Read<Preferences>("preferences") ?? new();
        if (!prefs.UpdatedCorners)
        {
            if (prefs.CapsuleRadius == 21) prefs.CapsuleRadius = 10;
            prefs.UpdatedCorners = true;
        }
        shelfFiles = store.Read<string[]>("file-shelf") ?? [];
        extras.SetWeatherPlace(prefs.WeatherPlace);
        Title = Native.Title;
        Width = 120;
        Height = 6;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        ResizeMode = ResizeMode.NoResize;
        ShowActivated = false;
        ShowInTaskbar = false;
        Topmost = true;
        Background = Brushes.Transparent;
        Content = new Grid { ClipToBounds = true, Children = { glass } };
        glass.Child = layers;
        layers.SizeChanged += (_, _) => AlignViews();
        AllowDrop = true;
        PreviewDragOver += ShelfDragOver;
        PreviewDragLeave += (_, _) => SetShelfDropHighlight(false);
        PreviewDrop += ShelfDrop;
        motion = new(this, glass);
        SourceInitialized += (_, _) => InitializeWindow();
        Closing += (_, e) => { if (!stopping) { e.Cancel = true; Collapse(); } };
        pointer.Tick += (_, _) => TrackPointer();
        PreviewMouseWheel += (_, e) =>
        {
            if (opened || !audio.Available) return;
            audio.SetVolume(audio.Volume + Math.Sign(e.Delta) * 2);
            e.Handled = true;
        };
        MouseUp += async (_, e) =>
        {
            if (e.ChangedButton == MouseButton.Middle) { e.Handled = true; await ControlMedia("toggle"); }
            if ((expandedHover || activeNotice?.Key == "track") && !opened && e.ChangedButton == MouseButton.Left) { e.Handled = true; Open(); }
            if (e.ChangedButton == MouseButton.Right && (!opened || e.OriginalSource is not TextBox))
            {
                e.Handled = true;
                ShowMenu();
            }
        };
        Deactivated += (_, _) =>
        {
            if (opened && !draggingShelfFiles && !(layers.IsMouseOver || context?.IsOpen == true)) Collapse();
        };
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            e.Handled = true;
            Collapse();
        };
        expiration.Tick += (_, _) => EndNotice();
        maintenance.Tick += (_, _) => Maintain();
        live.Tick += (_, _) => { UpdateLiveValues(); _ = RefreshExtras(); };
    }

    private Wf.Screen Display => Wf.Screen.AllScreens.FirstOrDefault(x => x.DeviceName == prefs.Monitor) ??
        Wf.Screen.PrimaryScreen ?? Wf.Screen.AllScreens[0];

    internal void Start()
    {
        new WindowInteropHelper(this).EnsureHandle();
        audio.Notify += Enqueue;
        media.Notify += Enqueue;
        system.Notify += Enqueue;
        media.Changed += OnMedia;
        audio.Changed += UpdateVolume;
        system.Changed += UpdateDevices;
        countdown.Changed += OnCountdown;
        countdown.Completed += title =>
        {
            if (prefs.TimerSound && !prefs.DoNotDisturb && !hiddenByGame) System.Media.SystemSounds.Exclamation.Play();
            Enqueue(new("Таймер", title, "", Glyph.Timer, 4));
        };
        audio.Start();
        system.Start();
        _ = media.Start();
        countdown.ResumeAfterLaunch();
        maintenance.Start();
        SystemEvents.DisplaySettingsChanged += DisplayChanged;
        SystemEvents.PowerModeChanged += PowerChanged;
        Render(animate: false);
    }

    private void InitializeWindow()
    {
        hwnd = new WindowInteropHelper(this).Handle;
        HwndSource.FromHwnd(hwnd)?.AddHook(WndProc);
        usb = Native.WatchUsb(hwnd);
        ApplyStyle();
        UpdateHotkey();
        Render(animate: false);
    }

    private void DisplayChanged(object? sender, EventArgs e) => Dispatcher.BeginInvoke(() => Render(animate: false));
    private void PowerChanged(object sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Resume) Dispatcher.BeginInvoke(() => countdown.ResumeAfterLaunch());
    }

    private nint WndProc(nint handle, int message, nint w, nint l, ref bool handled)
    {
        switch (message)
        {
            case Native.MouseActivateMessage when !opened:
                handled = true;
                return 3;
            case Native.HotkeyMessage:
                Dispatcher.BeginInvoke(() => { if (opened) Collapse(); else Open(); });
                handled = true;
                break;
            case Native.ProcessActivateMessage:
                Dispatcher.BeginInvoke(() => Open());
                handled = true;
                break;
            case Native.ProcessExitMessage:
                Dispatcher.BeginInvoke(() => { Stop(); Application.Current.Shutdown(); });
                break;
            case Native.RawInputMessage when opened && !draggingShelfFiles && Native.MousePressed(l):
                if (context?.IsOpen != true && Mouse.Captured == null && Native.GetCursorPos(out var cursor) && Native.WindowFromPoint(cursor) != hwnd)
                    Dispatcher.BeginInvoke(Collapse);
                break;
            case Native.DeviceChangeMessage when Native.UsbArrival(w, l):
                Enqueue(new("USB", "USB-устройство подключено", "", Glyph.Usb));
                break;
            case Native.DpiChangeMessage:
            case Native.DisplayChangeMessage:
                Dispatcher.BeginInvoke(() => Render(animate: false));
                break;
        }
        return 0;
    }

    internal void Stop()
    {
        if (stopping) return;
        stopping = true;
        pointer.Stop();
        maintenance.Stop();
        live.Stop();
        expiration.Stop();
        motion.Stop();
        SystemEvents.DisplaySettingsChanged -= DisplayChanged;
        SystemEvents.PowerModeChanged -= PowerChanged;
        if (usb != 0) Native.UnregisterDeviceNotification(usb);
        if (hwnd != 0) { Native.UnregisterHotKey(hwnd, 1); Native.WatchMouse(hwnd, false); }
    }

    private DateTime forceUntil;
    private void Maintain()
    {
        bool suppress = prefs.GameMode && DateTime.UtcNow > forceUntil && Native.Fullscreen(hwnd, Display);
        if (suppress != hiddenByGame)
        {
            hiddenByGame = suppress;
            if (suppress)
            {
                dragFromOutside = dropPreview = opened = expandedHover = false;
                Native.WatchMouse(hwnd, false);
                activeNotice = null;
                queue.Clear();
                expiration.Stop();
                pointer.Stop();
                enteredEdge = leftPreview = null;
                live.Stop();
                motion.Stop();
                layers.Children.Clear();
                Hide();
            }
            else
            {
                Render(animate: false);
            }
        }

    }

    private void TrackPointer()
    {
        if (opened || draggingShelfFiles || hiddenByGame || settings?.IsVisible == true || !Native.GetCursorPos(out var point)) return;

        bool pressed = Native.GetAsyncKeyState(1) < 0;
        bool insideDrop = dropZone.Contains(point.X, point.Y);
        if (!pressed) dragFromOutside = false;
        else if (!insideDrop) dragFromOutside = true;
        if (dropPreview)
        {
            if (pressed && insideDrop) return;
            dropPreview = false;
            if (activeNotice == null && !expandedHover) Dismiss();
            else Render();
            return;
        }
        if (dragFromOutside && insideDrop)
        {
            dropPreview = true;
            Render(animate: false);
            return;
        }

        bool inRevealZone = revealZone.Contains(point.X, point.Y);
        long now = Environment.TickCount64;
        if (activeNotice?.Key == "track")
        {
            if (inRevealZone || Native.WindowFromPoint(point) == hwnd) expandedHover = true;
            leftPreview = null;
            return;
        }
        if (!expandedHover)
        {
            if (!inRevealZone)
            {
                enteredEdge = null;
                revealRequiresExit = false;
                return;
            }
            if (revealRequiresExit) return;
            enteredEdge ??= now;
            if (now - enteredEdge < prefs.HoverDelay) return;
            expandedHover = true;
            leftPreview = null;
            Render();
            return;
        }

        bool inGap = point.X >= revealZone.Left && point.X < revealZone.Right && point.Y >= revealZone.Top &&
            Native.GetWindowRect(hwnd, out var panel) && point.Y < panel.Top;
        if (inRevealZone || inGap || context?.IsOpen == true || Native.WindowFromPoint(point) == hwnd)
        {
            leftPreview = null;
            return;
        }
        leftPreview ??= now;
        if (now - leftPreview < prefs.HideDelay) return;
        Dismiss();
    }

    internal void Open(Page nextPage = Page.Dashboard)
    {
        if (stopping) return;
        if (hiddenByGame)
        {
            forceUntil = DateTime.UtcNow.AddSeconds(3);
            hiddenByGame = false;
        }
        if (!opened) Native.WatchMouse(hwnd, true);
        dragFromOutside = dropPreview = false;
        opened = true;
        expandedHover = false;
        if (activeNotice != null) { activeNotice = null; expiration.Stop(); }
        page = nextPage;
        noticeFeedback = null;
        Render();
        Activate();
        if (Keyboard.FocusedElement is not FrameworkElement { IsLoaded: true } focused || !IsAncestorOf(focused)) Focus();
    }

    private void Collapse()
    {
        if (!opened) return;
        Dismiss();
    }

    private void Dismiss()
    {
        dropPreview = dragFromOutside = false;
        opened = expandedHover = false;
        revealRequiresExit = true;
        enteredEdge = leftPreview = null;
        activeNotice = null;
        expiration.Stop();
        queue.Clear();
        Native.WatchMouse(hwnd, false);
        Keyboard.ClearFocus();
        Render();
    }

    private ContextMenu? context;
    private void ShowMenu()
    {
        context = new ContextMenu { PlacementTarget = glass, Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint };
        (string Label, Action Run)[] items = [
            ("Домой", () => Open(Page.Home)), ("Большая панель", () => Open(Page.Dashboard)),
            ("Настройки", OpenSettings),
            (prefs.DoNotDisturb ? "Включить уведомления" : "Не беспокоить", ToggleDoNotDisturb),
            ("Выход", () => Application.Current.Shutdown()) ];
        foreach (var (label, run) in items)
        {
            var item = new MenuItem { Header = label };
            item.Click += (_, _) => run();
            context.Items.Add(item);
        }
        context.IsOpen = true;
    }

    internal void OpenSettings()
    {
        if (IsVisible) Dismiss();
        if (settings is { IsVisible: true }) { settings.Activate(); return; }
        settings = new SettingsWindow(prefs, extras, ApplySettings, () => hotkeyRegistered);
        settings.Show();
        settings.Activate();
    }

    internal void ToggleDoNotDisturb()
    {
        prefs.DoNotDisturb = !prefs.DoNotDisturb;
        ApplySettings();
    }

    private void ApplySettings()
    {
        store.Write("preferences", prefs);
        extras.SetWeatherPlace(prefs.WeatherPlace);
        ApplyStyle();
        UpdateHotkey();
        if (prefs.DoNotDisturb)
        {
            queue.Clear();
            if (activeNotice != null) { activeNotice = null; expiration.Stop(); }
        }
        Maintain();
        Render(animate: false);
    }

    private void ApplyStyle()
    {
        Ui.MotionScale = MotionScale;
        var color = ColorConverter.ConvertFromString(prefs.Accent) is Color chosen ? chosen : Color.FromRgb(10, 132, 255);
        Application.Current.Resources["Accent"] = new SolidColorBrush(color);
    }

    private void UpdateHotkey()
    {
        Native.UnregisterHotKey(hwnd, 1);
        hotkeyRegistered = false;
        var input = prefs.Hotkey.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (input.Length < 2 || !Enum.TryParse<Key>(input[^1], true, out var key)) return;
        uint modifiers = 0;
        foreach (var part in input[..^1])
            modifiers |= part.ToLowerInvariant() switch { "alt" => 1u, "ctrl" => 2u, "shift" => 4u, "win" => 8u, _ => 0u };
        if (modifiers > 0) hotkeyRegistered = Native.RegisterHotKey(hwnd, 1, modifiers | 0x4000, (uint)KeyInterop.VirtualKeyFromKey(key));
    }

    private void Enqueue(Notice notice)
    {
        if (stopping || hiddenByGame || prefs.DoNotDisturb || prefs.SilentEvents.Contains(notice.Category)) return;
        // Keep transport buttons under the pointer while the player updates.
        if (state == IslandState.Compact && expandedHover && countdown.State == null &&
            notice.Key is "track" or "playback") return;
        bool trackChanged = notice.Key == "track";
        if (!opened && !expandedHover && !trackChanged) return;
        if (trackChanged)
        {
            // The dashboard refreshes its own player. Never replay an old track from its queue.
            if (opened) return;
            queue.RemoveAll(n => n.Notice.Key is "track" or "playback");
            if (activeNotice?.Key == "playback")
            {
                expiration.Stop();
                activeNotice = null;
            }
        }
        if (notice.Key == "playback" && activeNotice?.Key == "track") return;
        var now = DateTime.UtcNow;
        foreach (var key in recent.Where(p => p.Value.Until <= now).Select(p => p.Key).ToArray()) recent.Remove(key);
        if (!trackChanged && recent.TryGetValue(notice.Identity, out var last) && last.Notice == notice) return;
        recent[notice.Identity] = (notice, now.AddSeconds(4));
        if (activeNotice?.Identity == notice.Identity)
        {
            activeNotice = notice;
            expiration.Stop();
            Render(animate: trackChanged);
            return;
        }
        queue.RemoveAll(n => n.Notice.Identity == notice.Identity || n.Until <= now);
        queue.Add((notice, now.AddSeconds(notice.Priority >= 3 ? 25 : 8)));
        if (queue.Count > 10) queue.Remove(queue.MinBy(n => n.Notice.Priority));
        if (opened && notice.Priority >= 3) Feedback(notice.Title + (notice.Detail.Length > 0 ? " · " + notice.Detail : ""));
        if (activeNotice is { } current && notice.Priority > current.Priority)
        {
            activeNotice = null;
            expiration.Stop();
        }
        ShowNext();
    }

    private void ShowNext()
    {
        if (opened || hiddenByGame || activeNotice != null) return;
        queue.RemoveAll(n => n.Until <= DateTime.UtcNow);
        if (queue.Count == 0) { if (state == IslandState.Notification) Render(); return; }
        var next = queue.MaxBy(n => n.Notice.Priority);
        activeNotice = next.Notice;
        queue.Remove(next);
        Render();
    }

    private void RestartNotice()
    {
        expiration.Stop();
        expiration.Interval = TimeSpan.FromSeconds(Math.Clamp(prefs.NoticeSeconds, 2, 4));
        expiration.Start();
    }

    private void EndNotice()
    {
        activeNotice = null;
        expiration.Stop();
        if (!dropPreview) ShowNext();
    }

    private IslandState State() => opened ? page == Page.Dashboard ? IslandState.Dashboard : IslandState.Expanded :
        dropPreview ? IslandState.Compact : activeNotice != null ? IslandState.Notification : expandedHover
            ? IslandState.Compact : IslandState.Idle;

    private void Render(bool animate = true)
    {
        if (hwnd == 0 || hiddenByGame || stopping) return;
        var previous = state;
        var target = State();
        state = target;
        var (w, h) = target switch
        {
            IslandState.Idle => (120d, 6d),
            IslandState.Compact when dropPreview => (DropWidth, DropHeight),
            IslandState.Compact => ((countdown.State != null ? 268d : media.Current != null ? 372d : 188d) * prefs.CapsuleScale, 42d * prefs.CapsuleScale),
            IslandState.Notification when activeNotice?.Key == "track" => (360d, 112d),
            IslandState.Notification => (328d, 66d),
            IslandState.Dashboard => (prefs.DashboardWidth, prefs.DashboardHeight),
            _ => (430d, page == Page.Player ? 340d : 410d)
        };
        var screen = Display;
        double dpi = Native.ScreenScale(screen);
        int revealWidth = (int)Math.Round(prefs.RevealWidth * dpi);
        int center = screen.Bounds.Left + (int)Math.Round(screen.Bounds.Width * prefs.Horizontal / 100);
        revealZone = new System.Drawing.Rectangle(center - revealWidth / 2, screen.Bounds.Top, revealWidth, (int)Math.Ceiling(prefs.RevealHeight * dpi));
        int dropWidth = (int)Math.Round(DropWidth * dpi);
        dropZone = new System.Drawing.Rectangle(Math.Clamp(center - dropWidth / 2, screen.Bounds.Left,
            Math.Max(screen.Bounds.Left, screen.Bounds.Right - dropWidth)), screen.Bounds.Top, dropWidth, (int)Math.Round(DropHeight * dpi));
        pointer.IsEnabled = !opened;
        double radius = target switch { IslandState.Idle => 3, IslandState.Compact when dropPreview => 16, IslandState.Compact => prefs.CapsuleRadius, IslandState.Notification => 14, _ => prefs.Radius };
        double zoom = dropPreview ? 1 : Math.Min(prefs.Scale, Math.Max(.55, Math.Min((screen.WorkingArea.Width / dpi - 12) / w, (screen.WorkingArea.Height / dpi - 12) / h)));
        double speed = animate ? MotionScale : 0;
        double duration = (target >= previous ? prefs.OpenDuration : prefs.CloseDuration) * speed;
        double fadeMs = Math.Min(duration * .8, 220 * speed);
        var transition = new Duration(TimeSpan.FromMilliseconds(Math.Max(0, fadeMs)));

        if (target == IslandState.Idle)
        {
            if (context?.IsOpen == true) context.IsOpen = false;
            ResetViewReferences();
            live.Stop();
            layers.IsHitTestVisible = false;
            motion.Move(hwnd, screen.Bounds, dpi, prefs.Horizontal / 100, prefs.Flare, w * zoom, h * zoom, radius * zoom,
                IsVisible ? duration : 0, prefs.Transition, true, () =>
                {
                    if (state != IslandState.Idle) return;
                    if (IsVisible) Hide();
                    layers.Children.Clear();
                });
            return;
        }
        GlassMaterial.Apply(glass, prefs);
        layers.IsHitTestVisible = true;
        ResetViewReferences();
        var content = target switch
        {
            IslandState.Compact when dropPreview => DropView(),
            IslandState.Compact => CompactWithShelf(),
            IslandState.Notification => NotificationView(activeNotice!),
            _ => PanelView()
        };
        var view = new Border
        {
            Child = content,
            Width = Math.Max(0, w - 2 / zoom),
            Height = Math.Max(0, h - 2 / zoom),
            RenderTransform = new ScaleTransform(zoom, zoom)
        };
        foreach (var stale in layers.Children.OfType<FrameworkElement>().Take(Math.Max(0, layers.Children.Count - 1)).ToArray())
            layers.Children.Remove(stale);
        var old = layers.Children.OfType<FrameworkElement>().LastOrDefault();
        if (fadeMs > 0 && old != null)
        {
            old.IsHitTestVisible = false;
            var fade = new DoubleAnimation(0, transition);
            fade.Completed += (_, _) => layers.Children.Remove(old);
            old.BeginAnimation(OpacityProperty, fade, HandoffBehavior.SnapshotAndReplace);
        }
        else layers.Children.Clear();

        layers.Children.Add(view);
        AlignViews();
        if (fadeMs > 0 && old != null)
            view.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, transition) { EasingFunction = new QuadraticEase() });
        motion.Move(hwnd, screen.Bounds, dpi, prefs.Horizontal / 100, prefs.Flare, w * zoom, h * zoom, radius * zoom,
            duration, prefs.Transition, onComplete: target == IslandState.Notification ? RestartNotice : null);
        live.IsEnabled = opened;
        UpdateLiveValues();
        _ = RefreshExtras();
    }

    private void AlignViews()
    {
        foreach (FrameworkElement view in layers.Children)
        {
            var scale = (ScaleTransform)view.RenderTransform;
            Canvas.SetLeft(view, (layers.ActualWidth - view.Width * scale.ScaleX) / 2);
        }
    }

    private void OnMedia()
    {
        if (hiddenByGame || stopping) return;
        if (dropPreview) return;
        if (opened) RefreshMediaCard();
        else if (expandedHover && activeNotice == null) Render();
    }

    private void OnCountdown()
    {
        if (hiddenByGame || stopping) return;
        if (expandedHover && activeNotice == null && (compactTimer != null) != (countdown.State != null)) { Render(); return; }
        UpdateTimer();
    }
}

internal sealed class IslandMotion(Window window, IslandSurface border)
{
    private readonly Stopwatch clock = new();
    private (double X, double Y, double W, double H, double R) from, current, target;
    private nint hwnd;
    private readonly TranslateTransform slide = new();
    private double dpi = 1, duration, elapsed, startY, endY;
    private double flare;
    private System.Drawing.Rectangle bounds;
    private double lastDpi;
    private double? previousFrame;
    private TransitionStyle style;
    private Action? completed;
    private (int X, int Y, int W, int H, int R)? last;

    internal void Move(nint handle, System.Drawing.Rectangle monitor, double scale, double center, double extension,
        double width, double height, double radius, double milliseconds, TransitionStyle motionStyle, bool closing = false, Action? onComplete = null)
    {
        hwnd = handle;
        dpi = scale;
        var w = width * scale;
        var h = height * scale;
        var next = (Math.Clamp(monitor.Left + center * monitor.Width - w / 2, monitor.Left, Math.Max(monitor.Left, monitor.Right - w)),
            (double)monitor.Top, w, h, radius * scale);
        // Move the glass inside a clipped window so it never crosses onto a monitor above.
        if (border.RenderTransform != slide) border.RenderTransform = slide;
        if (bounds != monitor || flare != extension)
        {
            bounds = monitor;
            flare = extension;
            last = null;
        }
        if (!window.IsVisible && !closing)
        {
            Stop();
            current = next;
            slide.Y = -height;
            Paint();
            window.Show();
        }
        if (closing && window.IsVisible) next = current;
        double offset = closing ? -next.Item4 / dpi : 0;
        if (clock.IsRunning && next == target && endY == offset && milliseconds >= 1)
        {
            completed = onComplete;
            return;
        }
        target = next;
        startY = slide.Y;
        endY = offset;
        if (current.W == 0 || milliseconds < 1 || (target == current && startY == endY))
        {
            Stop();
            slide.Y = endY;
            current = target;
            Paint();
            onComplete?.Invoke();
            return;
        }
        from = current;
        duration = milliseconds;
        elapsed = 0;
        previousFrame = null;
        style = motionStyle;
        completed = onComplete;
        if (!clock.IsRunning) CompositionTarget.Rendering += Frame;
        clock.Restart();
    }

    internal void Stop()
    {
        clock.Reset();
        CompositionTarget.Rendering -= Frame;
        completed = null;
    }

    private void Frame(object? sender, EventArgs e)
    {
        double now = clock.Elapsed.TotalMilliseconds;
        // Avoid skipping the first part of the morph after a delayed composition frame.
        if (previousFrame is { } lastFrame) elapsed += Math.Clamp(now - lastFrame, 0, 45);
        previousFrame = now;
        double t = Math.Min(1, elapsed / duration);
        double eased = style switch
        {
            TransitionStyle.Spring => 1 + 1.32 * Math.Pow(t - 1, 3) + .32 * Math.Pow(t - 1, 2),
            TransitionStyle.Quick => 1 - Math.Pow(1 - t, 4),
            _ => t * t * (3 - 2 * t)
        };
        double Lerp(double a, double b) => a + (b - a) * eased;
        slide.Y = t >= 1 ? endY : Math.Min(0, Lerp(startY, endY));
        current = (Lerp(from.X, target.X), Lerp(from.Y, target.Y), Lerp(from.W, target.W), Lerp(from.H, target.H), Lerp(from.R, target.R));
        Paint();
        if (t >= 1 || !window.IsVisible)
        {
            var finish = completed;
            Stop();
            finish?.Invoke();
        }
    }

    private void Paint()
    {
        var pixels = ((int)Math.Round(current.X), (int)Math.Round(current.Y), Math.Max(1, (int)Math.Round(current.W)),
            Math.Max(1, (int)Math.Round(current.H)), (int)Math.Round(current.R));
        border.SetReveal(slide.Y);
        if (last == pixels && lastDpi == dpi) return;
        var (x, y, w, h, r) = pixels;
        int wing = (int)Math.Round(flare * dpi);
        // Keep the content centred and trim only the outer curves at monitor edges.
        int left = Math.Clamp(x - bounds.Left, 0, wing);
        int right = Math.Clamp(bounds.Right - x - w, 0, wing);
        border.SetShape(left / dpi, right / dpi, Math.Min(r, Math.Min(w, h) / 2d) / dpi);
        if (!Native.SetWindowPos(hwnd, new nint(-1), x - left, y, w + left + right, h, 0x0010 | 0x0200)) return;
        lastDpi = dpi;
        last = pixels;
    }
}
