using System.Diagnostics;
using System.Windows.Interop;
using System.Windows.Media.Animation;
using Microsoft.Win32;

namespace V1Island;

internal enum IslandState { Idle, Compact, Notification, Expanded, Dashboard }
internal enum Page { Home, Player, Timer, Notes, Audio, Files, Buffer, Studio, Dashboard, Receive, Favorites, Sleep, Performance, Control, Writer, Actions, Room }

internal sealed partial class IslandWindow : Window
{
    private readonly Store store;
    internal UpdateCheck Updates { get; }
    private readonly Countdown countdown;
    private readonly MediaService media;
    private readonly AudioService audio;
    private readonly SystemService system;
    private readonly Extras extras;
    private readonly DispatcherTimer pointer = new(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(25) };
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
    private bool opened, hiddenByGame, expandedHover, stopping, revealRequiresExit;
    private long? enteredEdge, leftPreview;
    private bool anticipating;
    private System.Drawing.Rectangle revealZone, dropZone;
    private const int DropWidth = 420, DropHeight = 132;
    private bool dropPreview, dragFromOutside, windowDrag;
    private nint dragWindow;
    private Native.Rect dragBounds;
    private IslandState state;
    private Page page = Page.Home;
    private Notice? activeNotice;
    private SettingsWindow? settings;
    private string? noticeFeedback;
    private TimeSpan nextTelemetry;
    private bool checkingExtras;
    private double MotionScale => !measuringPages && SystemParameters.ClientAreaAnimation && !prefs.ReducedMotion ? prefs.Motion : 0;

    public IslandWindow(Store store, Countdown countdown, MediaService media, AudioService audio, SystemService system, Extras extras)
    {
        (this.store, this.countdown, this.media, this.audio, this.system, this.extras) = (store, countdown, media, audio, system, extras);
        Updates = new UpdateCheck(store);
        prefs = store.Read<Preferences>("preferences") ?? IslandProfiles.Minimal();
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
        SetResourceReference(ForegroundProperty,"Ink");
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        ResizeMode = ResizeMode.NoResize;
        ShowActivated = false;
        ShowInTaskbar = false;
        Topmost = true;
        Background = Brushes.Transparent;
        Content = new Grid { ClipToBounds = true, Children = { glass, rail } };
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
            if ((expandedHover || activeNotice?.Key == "track") && !opened && e.ChangedButton == MouseButton.Left) { e.Handled = true; Open(prefs.ClickTarget.Page); }
            if (e.ChangedButton == MouseButton.Right && (!opened || e.OriginalSource is not TextBox))
            {
                e.Handled = true;
                ShowMenu();
            }
        };
        Deactivated += (_, _) =>
        {
            if (opened && !choosingFavorite && !draggingShelfFiles && !(rail.IsMouseOver || layers.IsMouseOver || context?.IsOpen == true)) Collapse();
        };
        PreviewMouseRightButtonUp += (_, e) =>
        {
            if (opened && ShortcutTarget(e, PanelScope) is { } id)
            {
                OpenSettings();
                settings?.EditShortcut(id);
            }
        };
        PreviewKeyDown += (_, e) =>
        {
            if (opened && HandleLocalShortcut(e, PanelScope, layers)) return;
            if (opened && page == Page.Notes && !tasksSelected && e.Key == Key.N && Keyboard.Modifiers == ModifierKeys.Control)
            { e.Handled = true; NewNote(); return; }
            if (e.Key != Key.Escape) return;
            e.Handled = true;
            if (cancelShelfRename != null) { cancelShelfRename(); return; }
            Collapse();
        };
        expiration.Tick += (_, _) => EndNotice();
        maintenance.Tick += async (_, _) => { Maintain(); CheckTimes(); await CheckSleep(); };
        live.Tick += (_, _) => { UpdateLiveValues(); _ = RefreshExtras(); };
    }

    private Wf.Screen Display => prefs.Display();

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
        Updates.Start();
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
        RegisterShortcuts();
        Render(animate: false);
    }

    private void DisplayChanged(object? sender, EventArgs e) => Dispatcher.BeginInvoke(() => Render(animate: false));
    private void PowerChanged(object sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Resume) Dispatcher.BeginInvoke(() =>
        {
            countdown.ResumeAfterLaunch();
            Updates.Start();
        });
    }

    private nint WndProc(nint handle, int message, nint w, nint l, ref bool handled)
    {
        switch (message)
        {
            case Native.MouseActivateMessage when !opened:
                handled = true;
                return 3;
            case Native.HotkeyMessage:
                DispatchShortcut((int)w);
                handled = true;
                break;
            case Native.ProcessActivateMessage:
                Dispatcher.BeginInvoke(() => Open());
                handled = true;
                break;
            case Native.ProcessExitMessage:
                Dispatcher.BeginInvoke(() => { Stop(); Application.Current.Shutdown(); });
                break;
            case Native.RawInputMessage when opened && !choosingFavorite && !draggingShelfFiles && Native.MousePressed(l):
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
        Updates.Dispose();
        share?.Dispose();
        receiving?.Cancel();
        flushDraft?.Invoke();
        RetryDrafts();
        pointer.Stop();
        maintenance.Stop();
        live.Stop();
        expiration.Stop();
        motion.Stop();
        SystemEvents.DisplaySettingsChanged -= DisplayChanged;
        SystemEvents.PowerModeChanged -= PowerChanged;
        if (usb != 0) Native.UnregisterDeviceNotification(usb);
        if (hwnd != 0) { ReleaseShortcuts(); Native.WatchMouse(hwnd, false); }
    }

    private DateTime forceUntil;
    private void Maintain()
    {
        if (HasDrafts && Environment.TickCount64 >= retryDraftsAt) RetryDrafts();
        bool suppress = prefs.GameMode && settings?.IsActive != true && DateTime.UtcNow > forceUntil && Native.Fullscreen(hwnd, Display);
        if (suppress != hiddenByGame)
        {
            hiddenByGame = suppress;
            if (suppress)
            {
                anticipating = dragFromOutside = dropPreview = opened = expandedHover = false;
                Native.WatchMouse(hwnd, false);
                activeNotice = null;
                queue.Clear();
                expiration.Stop();
                pointer.Stop();
                enteredEdge = leftPreview = null;
                live.Stop();
                motion.Stop();
                flushDraft?.Invoke();
                HideRail();
                layers.Children.Clear();
                Hide();
            }
            else
            {
                Render(animate: false);
            }
        }

    }

    private bool IsWindowDrag(bool pressed)
    {
        if (!pressed)
        {
            dragWindow = 0;
            windowDrag = false;
            return false;
        }
        // Keep ignoring this gesture through snap previews and changes of focus.
        if (windowDrag) return true;
        if (Native.MovingOrSizingWindow()) return windowDrag = true;

        // Some custom title bars reposition the window outside the system move loop.
        var foreground = Native.GetForegroundWindow();
        if (foreground == 0 || foreground == hwnd || !Native.GetWindowRect(foreground, out var bounds))
            return false;
        if (foreground == dragWindow)
        {
            if (bounds.Left != dragBounds.Left || bounds.Top != dragBounds.Top ||
                bounds.Right != dragBounds.Right || bounds.Bottom != dragBounds.Bottom)
                windowDrag = true;
        }
        else
        {
            dragWindow = foreground;
            dragBounds = bounds;
        }
        return windowDrag;
    }

    private void TrackPointer()
    {
        if (capturing || opened || draggingShelfFiles || hiddenByGame || !Native.GetCursorPos(out var point)) return;

        bool pressed = Native.GetAsyncKeyState(1) < 0;
        if (IsWindowDrag(pressed))
        {
            dragFromOutside = false;
            enteredEdge = leftPreview = null;
            revealRequiresExit = revealZone.Contains(point.X, point.Y);
            if (dropPreview || anticipating || expandedHover)
            {
                dropPreview = anticipating = expandedHover = false;
                Render(animate: false);
            }
            return;
        }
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
        if (activeNotice != null)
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
                if (anticipating)
                {
                    anticipating = false;
                    Render();
                }
                revealRequiresExit = false;
                return;
            }
            if (revealRequiresExit) return;
            if (enteredEdge == null)
            {
                enteredEdge = now;
                // Show only a shallow lip while waiting for intentional hover.
                if (prefs.HoverDelay >= 100 && MotionScale > 0 && prefs.OpenDuration > 0 && !pressed)
                {
                    anticipating = true;
                    Render();
                }
            }
            if (now - enteredEdge < prefs.HoverDelay) return;
            anticipating = false;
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

    internal void Open(Page nextPage = Page.Home)
    {
        if (stopping) return;
        if (hiddenByGame)
        {
            forceUntil = DateTime.UtcNow.AddSeconds(3);
            hiddenByGame = false;
        }
        if (nextPage != Page.Dashboard) tileEditor = null;
        if (!opened)
        {
            sharedHeight = null;
            Native.WatchMouse(hwnd, true);
        }
        dragFromOutside = dropPreview = false;
        opened = true;
        expandedHover = false;
        if (activeNotice != null) { activeNotice = null; expiration.Stop(); }
        page = nextPage;
        noticeFeedback = HasDrafts ? DraftWarning : null;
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
        tileEditor = null;
        dropPreview = dragFromOutside = false;
        anticipating = opened = expandedHover = false;
        revealRequiresExit = true;
        enteredEdge = leftPreview = null;
        activeNotice = null;
        expiration.Stop();
        queue.Clear();
        Native.WatchMouse(hwnd, false);
        if (IsKeyboardFocusWithin) Keyboard.ClearFocus();
        Render();
    }

    internal bool QuietMode => prefs.DoNotDisturb;
    private ContextMenu? context;
    private void ShowMenu()
    {
        context = new ContextMenu { MinWidth = 224, PlacementTarget = glass, Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint };
        (string Label, string Glyph, Action Run)[] items = [
            ("Домой", Glyph.Home, () => Open(Page.Home)),
            ("Большая панель", Glyph.Grid, () => Open(Page.Dashboard)),
            ("Избранное", "\uE734", () => Open(Page.Favorites)),
            ("Снимок области", Glyph.Camera, Screenshot),
            ("Таймер сна", "\uE708", () => Open(Page.Sleep)),
            ("Нагрузка ПК", Glyph.Monitor, () => Open(Page.Performance)),
            ("Настройки", Glyph.Settings, OpenSettings),
            (prefs.DoNotDisturb ? "Включить уведомления" : "Не беспокоить",
                prefs.DoNotDisturb ? "\uE7F4" : "\uE7ED", ToggleDoNotDisturb),
            ("Выход", "\uE7E8", () => Application.Current.Shutdown()) ];
        foreach (var (label, glyph, run) in items)
        {
            var icon = Ui.Icon(glyph,15,Ui.Muted);
            icon.Margin = new Thickness(0,0,11,0);
            var item = new MenuItem { Header = label, Icon = icon };
            item.Click += (_, _) => run();
            context.Items.Add(item);
        }
        context.IsOpen = true;
    }

    internal void OpenSettings()
    {
        if (IsVisible) Dismiss();
        if (settings is { IsVisible: true }) { settings.Activate(); return; }
        settings = new SettingsWindow(prefs, extras, ApplySettings, this);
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
        RefreshSettings();
    }

    private void RefreshSettings()
    {
        extras.SetWeatherPlace(prefs.WeatherPlace);
        ApplyStyle();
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
        Ui.ApplyTheme(prefs.WhiteTheme);
    }

    private void Enqueue(Notice notice)
    {
        if (capturing || stopping || hiddenByGame || prefs.DoNotDisturb || prefs.SilentEvents.Contains(notice.Category)) return;
        bool micChanged = notice.Key == "mic-mute";
        if (micChanged && opened)
        {
            Feedback(notice.Title);
            return;
        }
        // Keep the mute control under the pointer while its indicator updates.
        if (micChanged && expandedHover && state == IslandState.Compact && microphoneIndicators.Count > 0) return;
        // Keep transport buttons under the pointer while the player updates.
        if (state == IslandState.Compact && expandedHover && countdown.State == null &&
            notice.Key is "track" or "playback") return;
        bool trackChanged = notice.Key == "track";
        if (opened)
        {
            if (notice.Priority >= 3) Feedback(notice.Title + (notice.Detail.Length > 0 ? " · " + notice.Detail : ""));
            return;
        }
        if (!expandedHover && !trackChanged && !micChanged && !prefs.WakeOnEvents && notice.Category != "Таймер") return;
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
        if (!trackChanged && !micChanged && recent.TryGetValue(notice.Identity, out var last) && last.Notice == notice) return;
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
        expiration.Interval = TimeSpan.FromSeconds(Math.Clamp(prefs.DurationFor(activeNotice?.Key == "track"), 2, 4));
        expiration.Start();
    }

    private void EndNotice()
    {
        activeNotice = null;
        expiration.Stop();
        if (!dropPreview) ShowNext();
    }

    private IslandState State() => opened ? page == Page.Dashboard ? IslandState.Dashboard : IslandState.Expanded :
        dropPreview ? IslandState.Compact : activeNotice != null ? IslandState.Notification : expandedHover || anticipating
            ? IslandState.Compact : IslandState.Idle;

    internal double CapsuleWidth => (countdown.State != null || clocks?.Count > 0 ? 268d : media.Current != null ? 372d : 188d) * prefs.CapsuleScale
        + (sleepDue.HasValue ? SleepBadgeWidth : 0) + CapsuleButtonSpace * prefs.SelectedCapsuleItems.Count()
        - (prefs.ShowCapsuleFiles ? 0 : 35); // 28 DIP кнопка и 7 DIP отступ

    private Page renderedPage;
    private void Render(bool animate = true)
    {
        flushDraft?.Invoke();
        flushDraft = null;
        if (hwnd == 0 || hiddenByGame || stopping) return;
        if (!opened || page is not (Page.Receive or Page.Room)) receiving?.Cancel();
        if (opened || dropPreview || activeNotice != null || hiddenByGame)
        {
            anticipating = false;
            enteredEdge = null;
        }
        var previous = state;
        var target = State();
        state = target;
        var (w, h) = target switch
        {
            IslandState.Idle => (120d, 6d),
            IslandState.Compact when dropPreview => (DropWidth, DropHeight),
            IslandState.Compact => (CapsuleWidth, 38d * prefs.CapsuleScale),
            IslandState.Notification => prefs.NoticeSize(activeNotice?.Key == "track"),
            IslandState.Dashboard or IslandState.Expanded when prefs.FixedPanel && tileEditor == null =>
                (prefs.DashboardWidth, sharedHeight ??= SharedPanelHeight(prefs.DashboardWidth, prefs.ScaleFor(target))),
            IslandState.Dashboard => (prefs.DashboardWidth, prefs.DashboardHeight),
            _ => (660d, PreferredHeight(page))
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
        double radius = target switch { IslandState.Idle => 3, IslandState.Compact when dropPreview => 16, IslandState.Compact => prefs.CapsuleRadius, IslandState.Notification => prefs.NotificationRadius(activeNotice?.Key == "track"), _ => prefs.Radius };
        double zoom = dropPreview ? 1 : prefs.FitScale(screen, dpi, w, h + (opened ? 50 : 0), target,
            target == IslandState.Notification ? prefs.NoticeMultiplier(activeNotice?.Key == "track") : 1);
        double speed = animate ? MotionScale : 0;
        double duration = (target >= previous ? prefs.OpenDuration : prefs.CloseDuration) * speed;
        bool expanding = previous is IslandState.Compact or IslandState.Notification &&
            target is IslandState.Dashboard or IslandState.Expanded && IsVisible && duration > 0;
        bool navigating = opened && renderedPage != page && previous >= IslandState.Expanded;
        renderedPage = page;
        bool entering = previous != target || navigating;
        double fadeMs = dropPreview || anticipating ? 0 : Math.Min(duration * .82, (entering ? 260 : 115) * speed);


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
                    HideRail();
                    layers.Children.Clear();
                });
            return;
        }
        GlassMaterial.Apply(glass, prefs);
        if (entering && fadeMs > 0 && prefs.GlassEdge > 0)
            GlassMaterial.RevealEdge(glass, duration);
        layers.IsHitTestVisible = !anticipating;
        ResetViewReferences();
        if (opened && tileEditor == null) ShowRail(w, zoom, navigating);
        else HideRail();
        var content = target switch
        {
            IslandState.Compact when anticipating => new Border(),
            IslandState.Compact when dropPreview => DropView(),
            IslandState.Compact => CompactWithShelf(),
            IslandState.Notification => NotificationView(activeNotice!),
            _ => PanelView(entering && !expanding ? fadeMs : 0)
        };
        if (target == IslandState.Dashboard && prefs.AutoTiles && tileEditor == null)
        {
            UpdateLiveValues();
            WriteWeather();
            if (!prefs.FixedPanel) h = FitDashboard(content, w, zoom);
        }
        if (!prefs.FixedPanel && opened && page is Page.Notes or Page.Control or Page.Actions or Page.Favorites or Page.Sleep)
        {
            content.Measure(new Size(w-2/zoom,h-2/zoom));
            h = Math.Clamp(Math.Ceiling(content.DesiredSize.Height + 2/zoom),170,h);
        }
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
            var fade = new DoubleAnimation(old.Opacity, 0, TimeSpan.FromMilliseconds(fadeMs * .48))
            {
                EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
            };
            fade.Completed += (_, _) => layers.Children.Remove(old);
            old.BeginAnimation(OpacityProperty, fade, HandoffBehavior.SnapshotAndReplace);
        }
        else layers.Children.Clear();

        layers.Children.Add(view);
        AlignViews();
        if (expanding) view.Opacity = 0;
        else if (fadeMs > 0 && old != null)
        {
            // Keep the zoom and the final layout fixed. Only move the painted content.
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            var delay = TimeSpan.FromMilliseconds(fadeMs * .12);
            view.Opacity = 0;
            var appear = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(fadeMs * .85))
                { BeginTime = delay, EasingFunction = ease };
            view.BeginAnimation(OpacityProperty, appear);
            if (entering)
            {
                var lift = new TranslateTransform();
                content.RenderTransform = lift;
                double travel = navigating ? 7 : target == IslandState.Compact ? 3 : 11;
                lift.BeginAnimation(TranslateTransform.YProperty,
                    new DoubleAnimation(travel, 0, TimeSpan.FromMilliseconds(fadeMs))
                    { EasingFunction = ease, FillBehavior = FillBehavior.Stop });
            }
        }
        motion.Move(hwnd, screen.Bounds, dpi, prefs.Horizontal / 100, prefs.Flare, w * zoom, h * zoom, radius * zoom,
            anticipating && duration > 0 ? prefs.HoverDelay : duration, prefs.Transition,
            onComplete: target == IslandState.Notification ? RestartNotice : null, hint: anticipating, expandingView: expanding ? view : null);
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
        else if (activeNotice is { Key: "track" } notice && notificationCover is { } cover &&
                 media.Current is { Art: { } art } track && track.Title == notice.Title && track.Artist == notice.Detail &&
                 (cover.Background as ImageBrush)?.ImageSource != art)
        {
            cover.Child = null;
            cover.Background = new ImageBrush(art) { Stretch = Stretch.UniformToFill };
            cover.CornerRadius = new CornerRadius(cover.Width / 5);
            AnimateCover(cover, Math.Min(240, prefs.OpenDuration) * MotionScale);
        }
        else if (expandedHover && activeNotice == null) Render();
    }

    private void OnCountdown()
    {
        if (hiddenByGame || stopping) return;
        if (expandedHover && activeNotice == null && (compactTimer != null) != (countdown.State != null || clocks?.Count > 0)) { Render(); return; }
        UpdateTimer();
    }
}

internal sealed class IslandMotion(Window window, IslandSurface border, nint behind = 0)
{
    private readonly Stopwatch clock = new();
    private (double X, double Y, double W, double H, double R) from, current, target;
    private nint hwnd;
    private double visibleFraction;
    private FrameworkElement? expandingView;
    private (double X, double Y, double W, double H, double R)? viewport;
    private double dpi = 1, duration, elapsed, startFraction, endFraction;
    private double flare;
    private System.Drawing.Rectangle bounds;
    private double lastDpi;

    private TransitionStyle style;
    private Action? completed;
    private (int X, int Y, int W, int H, int R)? last;

    internal void Move(nint handle, System.Drawing.Rectangle monitor, double scale, double center, double extension,
        double width, double height, double radius, double milliseconds, TransitionStyle motionStyle, bool closing = false, Action? onComplete = null, bool hint = false, FrameworkElement? expandingView = null)
    {
        hwnd = handle;
        dpi = scale;
        var w = width * scale;
        var h = height * scale;
        var next = (Math.Clamp(monitor.Left + center * monitor.Width - w / 2, monitor.Left, Math.Max(monitor.Left, monitor.Right - w)),
            (double)monitor.Top, w, h, radius * scale);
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
            visibleFraction = 0;
            Paint();
            window.Show();
        }
        if (closing && window.IsVisible) next = current;
        double destination = closing ? 0 : hint ? .22 : 1;
        if (clock.IsRunning && next == target && endFraction == destination && milliseconds >= 1)
        {
            completed = onComplete;
            return;
        }
        if (!closing && this.expandingView != null) this.expandingView.Opacity = 1;
        this.expandingView = expandingView;
        if (!closing)
            viewport = expandingView != null && next.Item3 >= current.W && next.Item4 >= current.H ? next : null;
        target = next;
        startFraction = visibleFraction;
        endFraction = destination;
        if (current.W == 0 || milliseconds < 1 || (target == current && startFraction == endFraction))
        {
            Stop();
            visibleFraction = endFraction;
            current = target;
            Paint();
            onComplete?.Invoke();
            return;
        }
        from = current;
        if (viewport != null) Paint();
        // A reversal should only take the time needed for the remaining travel.
        double distance = Math.Abs(endFraction - startFraction);
        if (!hint && current == target && distance > 0)
            milliseconds *= Math.Clamp(Math.Sqrt(distance), .32, 1);
        duration = milliseconds;
        elapsed = 0;

        style = motionStyle;
        completed = onComplete;
        if (!clock.IsRunning) CompositionTarget.Rendering += Frame;
        clock.Restart();
    }

    internal void Stop()
    {
        if (expandingView != null) expandingView.Opacity = 1;
        expandingView = null;
        viewport = null;
        clock.Reset();
        CompositionTarget.Rendering -= Frame;
        completed = null;
    }

    private void Frame(object? sender, EventArgs e)
    {
        double now = clock.Elapsed.TotalMilliseconds;
        elapsed = now;
        double t = Math.Min(1, elapsed / duration);
        double eased = Progress(t, style);
        if (expandingView != null)
        {
            eased = Math.Clamp(eased, 0, 1);
            // Keep the dashboard out of the small capsule until its columns fit.
            double opacity = Math.Clamp((eased - .45) / .52, 0, 1);
            expandingView.Opacity = opacity * opacity * (3 - 2 * opacity);
        }
        double Lerp(double a, double b) => a + (b - a) * eased;
        // The reveal stays inside the final window even for the spring preset.
        double reveal = endFraction < startFraction ? t * t * (3 - 2 * t)
            : endFraction < 1 ? 1 - Math.Pow(1 - t, 2)
            : style == TransitionStyle.Quick ? 1 - Math.Pow(1 - t, 3)
            : style == TransitionStyle.Spring ? Math.Clamp(eased, 0, 1)
            : Progress(t, TransitionStyle.Smooth);
        visibleFraction = t >= 1 ? endFraction : startFraction + (endFraction - startFraction) * reveal;
        current = t >= 1 ? target : (Lerp(from.X, target.X), Lerp(from.Y, target.Y),
            Lerp(from.W, target.W), Lerp(from.H, target.H), Lerp(from.R, target.R));
        Paint();
        if (t >= 1 || !window.IsVisible)
        {
            var finish = completed;
            Stop();
            finish?.Invoke();
        }
    }

    internal static double Progress(double t, TransitionStyle style)
    {
        double u = 1 - t;
        return style switch
        {
            TransitionStyle.Spring => 1 - (1 + 8 * t) * Math.Exp(-8 * t) + .00301916 * t,
            TransitionStyle.Quick => 1 - u * u * u * u,
            _ => 1 - u * u * u * (1 + 3 * t)
        };
    }

    private void Paint()
    {
        // Allocate the final native window once. Only the glass and its clip change per frame.
        var frame = viewport ?? current;
        var owner = (IslandWindow)window;
        int extra = owner.PositionRail(current.W / dpi, current.H / dpi, visibleFraction, dpi);
        var pixels = ((int)Math.Round(frame.X), (int)Math.Round(frame.Y), Math.Max(1, (int)Math.Round(frame.W)),
            Math.Max(1, (int)Math.Round(frame.H) + extra), (int)Math.Round(frame.R));
        border.SetViewport(Math.Max(0, current.X - frame.X) / dpi,
            Math.Max(0, frame.X + frame.W - current.X - current.W) / dpi,
            Math.Max(0, frame.H - current.H) / dpi, current.R / dpi);
        border.SetReveal(visibleFraction);
        if (last == pixels && lastDpi == dpi) return;
        var (x, y, w, h, _) = pixels;
        int wing = (int)Math.Round(flare * dpi);
        // Keep the content centred and trim only the outer curves at monitor edges.
        int left = Math.Clamp(x - bounds.Left, 0, wing);
        int right = Math.Clamp(bounds.Right - x - w, 0, wing);
        border.SetShape(left / dpi, right / dpi, current.R / dpi);
        if (!Native.SetWindowPos(hwnd, behind == 0 ? new nint(-1) : behind, x - left, y, w + left + right, h, 0x0010 | 0x0200)) return;
        lastDpi = dpi;
        last = pixels;
    }
}
