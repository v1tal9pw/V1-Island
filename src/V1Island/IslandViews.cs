using System.Diagnostics;
using System.Windows.Automation;
using System.Windows.Documents;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using NAudio.CoreAudioApi;

namespace V1Island;

internal sealed partial class IslandWindow
{
    private TextBlock? compactTimer, timerDisplay, timerCaption, clockDisplay, clockDate, volumeLabel, deviceList, weatherDisplay, hardwareDisplay, feedback;
    private Slider? volumeSlider, seekSlider;
    private TextBlock? seekTimes, weatherIcon;
    private Border? mediaHost, batteryCard;
    private Button? timerPause, timerReset, timerCancel;
    private Ellipse? timerRing;
    private int noteIndex;
    private bool tasksSelected;

    private void ResetViewReferences()
    {
        noteEditor = null;
        refreshActionTimers = null;
        showTimes = null;
        updateLevel = null;
        microphoneIndicators.Clear();
        cancelShelfRename = null;
        sleepBadge = null;
        sleepReadout = null;
        sleepShortcut = null;
        notificationCover = null;
        lyrics = null;
        compactTimer = timerDisplay = timerCaption = clockDisplay = clockDate = volumeLabel = deviceList = weatherDisplay = hardwareDisplay = feedback = seekTimes = weatherIcon = null;
        volumeSlider = seekSlider = null;
        mediaHost = batteryCard = null;
        timerRing = null;
        timerPause = timerReset = timerCancel = null;
    }

    private FrameworkElement CompactView()
    {
        var track = media.Current;
        if (countdown.State is { } running)
        {
            compactTimer = Ui.Text(countdown.Display, 14, true);
            return MicroLayout(Glyph.Timer, running.Rest ? "Перерыв Pomodoro" : running.Mode, compactTimer, null);
        }
        if (clocks?.FirstOrDefault() is { } clock)
        {
            compactTimer = Ui.Text(ClockText(clock),14,true);
            return MicroLayout(Glyph.Timer,clock.Label,compactTimer,null);
        }
        if (track != null)
        {
            var accent = track.Accent is { } color ? new SolidColorBrush(color) : Ui.Accent;
            var controls = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var indicator = track.Playing ? Ui.Wave(accent, MotionScale > 0) : Ui.Icon(Glyph.Music, 12, Ui.Muted);
            indicator.Width = 22;
            indicator.Margin = new Thickness(4, 0, 6, 0);
            controls.Children.Add(indicator);
            void AddControl(string label, string glyph, string command, bool enabled)
            {
                var button = Ui.Button(label, async () => await ControlMedia(command), glyph);
                button.Padding = new Thickness(0);
                button.Width = 30;
                button.Margin = new Thickness(1, 0, 1, 0);
                button.IsEnabled = enabled;
                if (command != "toggle") button.Background = Brushes.Transparent;
                controls.Children.Add(button);
            }
            AddControl("Предыдущий трек", Glyph.Previous, "prev", media.CanBack);
            AddControl(track.Playing ? "Пауза" : "Воспроизвести", track.Playing ? Glyph.Pause : Glyph.Play, "toggle", media.CanToggle);
            AddControl("Следующий трек", Glyph.Next, "next", media.CanNext);
            return MicroLayout(Glyph.Music, track.Title, controls, track);
        }

        var target = prefs.ClickTarget;
        var label = target.Page switch
        {
            Page.Dashboard => "Остров", Page.Buffer => "Буфер", Page.Studio => "OBS", Page.Favorites => "Запуск",
            Page.Sleep => "Сон", Page.Performance => "ПК", _ => target.Label
        };
        var idle = MicroLayout(Glyph.Home, label, new Border(), null);
        idle.ToolTip = "Открыть · " + target.Label;
        return idle;
    }

    private static void ShowClippedText(TextBlock label)
    {
        label.SizeChanged += (_, _) =>
        {
            var text = new FormattedText(label.Text, Labels.Culture, label.FlowDirection,
                new Typeface(label.FontFamily, label.FontStyle, label.FontWeight, label.FontStretch),
                label.FontSize, label.Foreground, VisualTreeHelper.GetDpi(label).PixelsPerDip);
            label.ToolTip = text.Width > label.ActualWidth + .5 ? label.Text : null;
        };
    }

    private Grid MicroLayout(string glyph, string title, FrameworkElement right, Track? track)
    {
        var left = track is { Art: not null } ? Cover(track, 26) : Ui.Tile(glyph, size: 23);
        left.Margin = new Thickness(0, 0, 9, 0);
        DockPanel.SetDock(left, Dock.Left);
        var labelRow = new DockPanel { LastChildFill = true };
        labelRow.Children.Add(left);
        var caption = Ui.Text(title, 12, true);
        if (track != null) ShowClippedText(caption);
        if (!measuringPages && track != null) AnimatePlayerChange(track, left, caption, null);
        labelRow.Children.Add(caption);
        return Ui.Split(labelRow, right).WithMargin(new Thickness(9, 0, 11, 0));
    }

    private Border? notificationCover;

    private FrameworkElement NotificationView(Notice notice)
    {
        if (notice.Key == "track")
        {
            var current = media.Current;
            var art = Cover(current?.Title == notice.Title && current.Artist == notice.Detail ? current : null, 78);
            notificationCover = art;
            if (art.Background is ImageBrush) AnimateCover(art, Math.Min(240, prefs.OpenDuration) * MotionScale);
            DockPanel.SetDock(art, Dock.Left);
            art.Margin = new Thickness(0, 0, 16, 0);
            var info = Ui.Stack(Ui.Text("Сейчас играет", 11, quiet: true),
                Ui.Text(notice.Title, 17, true).WithMargin(new Thickness(0, 4, 0, 2)),
                Ui.Text(notice.Detail, 13, quiet: true));
            info.VerticalAlignment = VerticalAlignment.Center;
            foreach (var line in info.Children.OfType<TextBlock>().Skip(1)) ShowClippedText(line);
            SlideIn(info, TrackOffset);
            var card = new DockPanel { Margin = new Thickness(16, 0, 16, 0), Children = { art, info } };
            AutomationProperties.SetName(card, notice.Title + " " + notice.Detail);
            return card;
        }
        var icon = Ui.Tile(notice.Icon, size: 38);
        if (notice.MicMuted is bool muted)
        {
            icon.Background = muted ? Ui.Solid(245, 188, 46, 63) : Ui.Solid(230, 21, 132, 105);
            var mark = MicMark(Ui.Icon(Glyph.Mic, 16, Brushes.White), out var slash);
            icon.Child = mark;
            SetMicMark(mark, slash, muted, true);
        }
        else Pulse(icon);
        icon.Margin = new Thickness(0, 0, 10, 0);
        DockPanel.SetDock(icon, Dock.Left);
        var title = Ui.Text(notice.Title, 14, true);
        var detail = Ui.Text(notice.Detail, 11, quiet: true);
        var text = Ui.Stack(title);
        if (!string.IsNullOrWhiteSpace(notice.Detail)) text.Children.Add(detail);
        if (notice.Progress is { } p)
        {
            var line = new Grid { Height = 3, Margin = new Thickness(0, 4, 0, 0) };
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Clamp(p, 0, 1), GridUnitType.Star) });
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1 - Math.Clamp(p, 0, 1), GridUnitType.Star) });
            var baseLine = new Border { CornerRadius = new CornerRadius(2), Background = Ui.Paint("TrackFill") };
            Grid.SetColumnSpan(baseLine, 2);
            line.Children.Add(baseLine);
            line.Children.Add(new Border { CornerRadius = new CornerRadius(2), Background = Ui.Meter });
            text.Children.Add(line);
        }
        text.VerticalAlignment = VerticalAlignment.Center;
        SlideIn(text, 9);
        var view = new DockPanel { Margin = new Thickness(12, 0, 13, 0), Children = { icon, text } };
        AutomationProperties.SetName(view, notice.Title + " " + notice.Detail);
        return view;
    }

    private FrameworkElement PanelView(double entryMs)
    {
        if (tileEditor != null) return TileEditorView(tileEditor);
        var root = new DockPanel { Margin = new Thickness(18, 15, 18, 15) };
        feedback = Ui.Text(measuringPages ? "" : noticeFeedback ?? "", 11, quiet: true);
        feedback.TextWrapping = TextWrapping.Wrap;
        feedback.MaxHeight = 44;
        feedback.Visibility = measuringPages || string.IsNullOrWhiteSpace(noticeFeedback) ? Visibility.Collapsed : Visibility.Visible;
        DockPanel.SetDock(feedback, Dock.Bottom);
        root.Children.Add(feedback);
        UIElement body = page switch
        {
            Page.Home => prefs.ClassicHome ? HomeView() : LaunchView(),
            Page.Control => ControlView(),
            Page.Actions => ActionsView(),
            Page.Writer => WriterView(),
            Page.Dashboard => DashboardView(entryMs),
            Page.Favorites => FavoritesView(),
            Page.Sleep => SleepView(),
            Page.Performance => PerformanceView(),
            Page.Receive or Page.Room => ReceiveView(page == Page.Room),
            Page.Buffer => BufferView(),
            Page.Studio => StudioView(),
            Page.Player => PlayerView(),
            Page.Timer => TimeTools(),
            Page.Notes => NotesView(),
            Page.Audio => AudioView(true),
            Page.Files => FileShelfView(),
            _ => HomeView()
        };
        FrameworkElement viewport = page is Page.Writer or Page.Actions or Page.Files or Page.Audio or Page.Timer
            ? (FrameworkElement)body : new FitContent(body);
        root.Children.Add(viewport);
        return root;
    }

    private StackPanel HomeView()
    {
        var home = Ui.Stack(MediaCard(false), TimerView(false), Ui.Card(QuickNote(), true), VolumeView(false));
        clockDisplay = Ui.Text("", 30, true);
        Typography.SetNumeralAlignment(clockDisplay, FontNumeralAlignment.Tabular);
        clockDate = Ui.Text("", 11, quiet: true);
        var clock = Ui.Stack(clockDisplay, clockDate);
        home.Children.Add(clock.WithMargin(new Thickness(3, 0, 0, 0)));
        return home;
    }

    internal static bool LeftColumn(Preferences options, string item) =>
        (item is "Музыка" or "Таймер" or "Заметки") != options.OppositeColumn.Contains(item);

    private FrameworkElement DashboardView(double entryMs)
    {
        var auto = prefs.AutoTiles && tileEditor == null ? new AutoTiles() : null;
        var left = Ui.Stack();
        var right = Ui.Stack();
        var ordered = tileEditor?.Order ?? prefs.Order.Concat(Labels.Widgets).Distinct();
        foreach (string item in ordered.Where(name => !prefs.Hidden.Contains(name)))
        {
            var widget = item switch
            {
                "Музыка" => MediaCard(true),
                "Таймер" => TimerView(false),
                "Заметки" => NotesSummary(),
                "Звук" => AudioView(false),
                "Заряд" => BatteryView(),
                "Погода" => WeatherView(),
                "Быстрые действия" => QuickActions(),
                "Мониторинг" when prefs.Hardware => HardwareView(),
                _ => null
            };
            if (widget != null)
            {
                if (auto != null && item == "Быстрые действия") auto.Shortcuts = widget;
                Panel column = auto != null ? auto :
                    (tileEditor?.Left.Contains(item) ?? LeftColumn(prefs, item)) ? left : right;
                if (entryMs > 0)
                {
                    // Both columns settle row by row within the original transition.
                    double phase = Math.Min(3, auto == null ? column.Children.Count : column.Children.Count / 2) * .09;
                    var offset = new TranslateTransform();
                    widget.RenderTransform = offset;
                    DoubleAnimationUsingKeyFrames Entry(double start, double end)
                    {
                        var motion = new DoubleAnimationUsingKeyFrames { FillBehavior = FillBehavior.Stop };
                        motion.KeyFrames.Add(new DiscreteDoubleKeyFrame(start, TimeSpan.Zero));
                        if (phase > 0) motion.KeyFrames.Add(new DiscreteDoubleKeyFrame(start, TimeSpan.FromMilliseconds(entryMs * phase)));
                        motion.KeyFrames.Add(new EasingDoubleKeyFrame(end, TimeSpan.FromMilliseconds(entryMs * (phase + .72)),
                            new CubicEase { EasingMode = EasingMode.EaseOut }));
                        return motion;
                    }
                    offset.BeginAnimation(TranslateTransform.YProperty, Entry(6, 0));
                    widget.BeginAnimation(OpacityProperty, Entry(.18, 1));
                }
                column.Children.Add(tileEditor == null ? widget : tileEditor.Wrap(item, widget));
            }
        }
        var configure = Ui.Button("Настроить виджеты", () => { OpenSettings(); settings?.ShowWidgets(); });
        if (tileEditor == null && (auto?.Children.Count ?? left.Children.Count + right.Children.Count) == 0)
            return EmptyPage(Glyph.Grid, "Все виджеты скрыты", "Выберите, что показывать на панели.", configure);
        if (auto != null) return PageBody(null, auto, configure);
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(11) });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        if (tileEditor == null)
        {
            Grid.SetColumn(right, 2);
            grid.Children.Add(left);
            grid.Children.Add(right);
            return PageBody(null, grid, configure);
        }
        var scrollRight = Ui.Scroll(right);
        Grid.SetColumn(scrollRight, 2);
        var scrollLeft = Ui.Scroll(left);
        tileEditor.RestoreScroll(scrollLeft, scrollRight);
        grid.Children.Add(scrollLeft);
        grid.Children.Add(scrollRight);
        return grid;
    }

    private Border MediaCard(bool full)
    {
        mediaHost = new Border();
        mediaHost.Child = MediaContents(full);
        return Ui.Card(mediaHost, !full);
    }

    private FrameworkElement MediaContents(bool full)
    {
        seekSlider = null;
        seekTimes = null;
        var track = media.Current;
        var accent = track?.Accent is { } color ? new SolidColorBrush(color) : Ui.Accent;
        var content = Ui.Stack();
        var heading = new DockPanel();
        var cover = Cover(track, page == Page.Player ? 128 : page == Page.Home ? 48 : full ? 68 : 40);
        cover.Margin = new Thickness(0, 0, 10, 0);
        DockPanel.SetDock(cover, Dock.Left);
        heading.Children.Add(cover);

        var text = Ui.Stack(Ui.Text(track?.Title ?? "Нет музыки", full ? 18 : 13, true),
            Ui.Text(track?.Artist is { Length: > 0 } artist ? artist : media.Failed ? "Медиасессии Windows недоступны" :
                track != null ? media.Selected?.SourceAppUserModelId ?? "" : "Запустите плеер", 11, quiet: true));
        text.VerticalAlignment = VerticalAlignment.Center;
        if (track != null) foreach (var line in text.Children.OfType<TextBlock>()) ShowClippedText(line);

        var toggle = Ui.Button(track?.Playing == true ? "Пауза" : "Воспроизвести", async () => await ControlMedia("toggle"),
            track?.Playing == true ? Glyph.Pause : Glyph.Play);
        toggle.IsEnabled = media.CanToggle;
        toggle.MinWidth = 34;
        if (track?.Playing == true)
        {
            toggle.Background = accent;
            if (accent is SolidColorBrush fill && toggle.Content is TextBlock symbol) symbol.Foreground = Ui.Contrast(fill.Color);
        }
        if (!measuringPages && track != null) AnimatePlayerChange(track, cover, text, toggle.Content as FrameworkElement);

        if (!full)
        {
            DockPanel.SetDock(toggle, Dock.Right);
            heading.Children.Add(toggle);
            heading.Children.Add(text);
            heading.MouseLeftButtonUp += (_, e) => { if (!toggle.IsMouseOver) { e.Handled = true; Open(Page.Player); } };
            return heading;
        }

        if (page == Page.Player)
        {
            heading.Children.Remove(cover);
            cover.HorizontalAlignment = HorizontalAlignment.Center;
            cover.Margin = new Thickness(0,0,0,12);
            content.Children.Add(cover);
            content.VerticalAlignment = VerticalAlignment.Center;
            foreach (var line in text.Children.OfType<TextBlock>()) line.TextAlignment = TextAlignment.Center;
        }
        heading.Children.Add(text);
        content.Children.Add(heading);
        var (position, duration, _) = media.Timeline();
        seekSlider = Ui.Slider("Перемотка", 1, duration.TotalSeconds > 0 ? position.TotalSeconds / duration.TotalSeconds : 0, ScheduleSeek);
        seekSlider.IsEnabled = media.CanSeek && duration > TimeSpan.Zero;
        seekSlider.Margin = new Thickness(0, 8, 0, 0);
        seekSlider.Resources["Meter"] = track?.Accent == null ? Ui.Meter : accent;
        seekTimes = Ui.Text("", 11, quiet: true);
        content.Children.Add(seekSlider);
        content.Children.Add(seekTimes);
        var previous = Ui.Button("Предыдущий трек", async () => await ControlMedia("prev"), Glyph.Previous);
        var next = Ui.Button("Следующий трек", async () => await ControlMedia("next"), Glyph.Next);
        previous.IsEnabled = media.CanBack;
        next.IsEnabled = media.CanNext;
        var transport = Ui.Row(previous, toggle, next);
        var playing = track?.Playing == true ? Ui.Wave(accent, MotionScale > 0) : Ui.Icon(Glyph.Music, 14, Ui.Muted);
        content.Children.Add(Ui.Split(transport, playing).WithMargin(new Thickness(0, 8, 0, 0)));
        var choices = media.Sessions.Select(session => (session.SourceAppUserModelId, (Action)(() => media.Select(session)))).ToList();
        choices.Insert(0, ("Автоматически", () => media.Select(null)));
        if (choices.Count > 1 && page != Page.Home)
        {
            var menu = Ui.Menu("Медиаплеер", choices);
            menu.HorizontalAlignment = HorizontalAlignment.Left;
            if (page == Page.Player) transport.Children.Add(menu);
            else content.Children.Add(menu);
        }
        return content;
    }

    private void AnimateCover(Border cover, double milliseconds)
    {
        if (milliseconds <= 0) return;
        var duration = TimeSpan.FromMilliseconds(milliseconds);
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var scale = new ScaleTransform();
        cover.RenderTransformOrigin = new Point(.5, .5);
        var shift = new TranslateTransform();
        cover.RenderTransform = new TransformGroup { Children = { scale, shift } };
        shift.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(TrackOffset * .45, 0, duration)
            { EasingFunction = ease, FillBehavior = FillBehavior.Stop });
        var settle = new DoubleAnimation(.92, 1, duration) { EasingFunction = ease, FillBehavior = FillBehavior.Stop };
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, settle);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, settle);
        cover.BeginAnimation(OpacityProperty, new DoubleAnimation(.3, 1, duration)
            { EasingFunction = ease, FillBehavior = FillBehavior.Stop });
    }

    private static Border Cover(Track? track, int size)
    {
        if (track?.Art is not { } art) return Ui.Tile(Glyph.Music, size: size);
        return new Border { Width = size, Height = size, CornerRadius = new CornerRadius(size / 5d),
            Background = new ImageBrush(art) { Stretch = Stretch.UniformToFill }, VerticalAlignment = VerticalAlignment.Center };
    }

    private DispatcherTimer? seekDelay;
    private void ScheduleSeek(double fraction)
    {
        seekDelay?.Stop();
        int version = media.TrackVersion;
        seekDelay = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(225) };
        seekDelay.Tick += async (sender, _) =>
        {
            ((DispatcherTimer)sender!).Stop();
            if (version == media.TrackVersion && opened && page is Page.Player or Page.Dashboard or Page.Home)
                await ControlMedia("seek", fraction);
        };
        seekDelay.Start();
    }

    private async Task ControlMedia(string action, double fraction = 0)
    {
        if (action is "prev" or "next")
        {
            seekDelay?.Stop();
            previousUntil = action == "prev" ? Environment.TickCount64 + 2500 : 0;
        }
        if (!await media.Send(action, fraction) && opened) Feedback("Медиасессия не приняла команду.");
    }

    private void RefreshMediaCard()
    {
        if (mediaHost == null) return;
        mediaHost.Child = MediaContents(page is Page.Player or Page.Dashboard || page == Page.Home && !prefs.ClassicHome);
        TintPlayer();
        UpdateLiveValues();
    }

    private Border TimerView(bool full)
    {
        timerDisplay = Ui.Text(countdown.State == null ? "00:00" : countdown.Display, full ? 29 : 15, true);
        Typography.SetNumeralAlignment(timerDisplay, FontNumeralAlignment.Tabular);
        timerCaption = Ui.Text("Таймер", full ? 13 : 11, quiet: true);
        if (!full)
        {
            var timer = Ui.Stack(timerCaption, timerDisplay);
            var button = Ui.Button("Открыть таймер", () => Open(Page.Timer), Glyph.Timer);
            var row = Ui.Split(timer, button);
            row.VerticalAlignment = VerticalAlignment.Center;
            return Ui.Card(row, true);
        }

        timerRing = new Ellipse { Stroke = Ui.Meter, StrokeThickness = 6, StrokeDashArray = new DoubleCollection { 0, 100 },
            RenderTransformOrigin = new Point(.5,.5), RenderTransform = new RotateTransform(-90) };
        timerCaption.TextAlignment = timerDisplay.TextAlignment = TextAlignment.Center;
        var readout = Ui.Stack(timerCaption, timerDisplay);
        readout.VerticalAlignment = VerticalAlignment.Center;
        var ring = new Grid { Width = 178, Height = 178, Children = {
            new Ellipse { Stroke = Ui.Paint("TrackFill"), StrokeThickness = 6 }, timerRing, readout } };
        timerPause = Ui.Button("Пауза", countdown.Toggle);
        timerReset = Ui.Button("Сброс", countdown.Reset);
        timerCancel = Ui.Button("Отмена", countdown.Cancel);
        var presets = Ui.Row([.. new[] { 1, 5, 10, 25 }.Select(m => Ui.Button($"{m} мин", () => countdown.Start(m))),
            Ui.Button("Pomodoro 25/5", () => countdown.Start(25, "Pomodoro"))]);
        var custom = Ui.Entry("Минуты от 1 до 1440, Enter — запустить", StartCustom, 4);
        var startCustom = Ui.Button("Запустить", () => StartCustom(custom.Text));
        void StartCustom(string value)
        {
            if (int.TryParse(value, out int mins) && mins is > 0 and <= 1440) { countdown.Start(mins); Feedback(""); }
            else Feedback("Введите целое число минут от 1 до 1440.");
        }

        var controls = Ui.Stack(Ui.Text("Быстрый старт", 16, true), presets.WithMargin(new Thickness(0,9,0,6)),
            Ui.InputRow(Ui.Hint(custom, "Своя длительность, мин"), startCustom),
            Ui.Row(Ui.Button("+1 мин", countdown.AddMinute), timerPause, timerReset, timerCancel).WithMargin(new Thickness(0,10,0,0)));
        controls.VerticalAlignment = VerticalAlignment.Center;
        return Ui.Card(Columns(ring, controls, .36));
    }

    private void UpdateTimer()
    {
        refreshActionTimers?.Invoke();
        var current = countdown.State;
        if (compactTimer != null) compactTimer.Text = current == null && clocks?.FirstOrDefault() is { } extra ? ClockText(extra) : countdown.Display;
        if (timerDisplay != null) timerDisplay.Text = current == null ? page == Page.Timer ? "00:00" : "Готов к запуску" : countdown.Display;
        if (timerCaption != null) timerCaption.Text = current is { } clock
            ? (clock.Rest ? "Перерыв Pomodoro" : clock.Mode) + (clock.End == null ? " · пауза" : "") : "Таймер";
        if (timerPause != null)
        {
            timerPause.IsEnabled = timerReset!.IsEnabled = timerCancel!.IsEnabled = current != null;
            timerPause.Content = current?.End == null ? "Продолжить" : "Пауза";
            AutomationProperties.SetName(timerPause, (string)timerPause.Content);
        }
        if (timerRing != null)
        {
            double remaining = current is { Initial: > 0 } ? Math.Clamp(countdown.Remaining.TotalSeconds / current.Initial, 0, 1) : 0;
            double arc = Math.PI * 172 / 6 * remaining;
            if (Math.Abs(timerRing.StrokeDashArray[0] - arc) > .0001)
                timerRing.StrokeDashArray = new DoubleCollection { arc, 100 };
        }
    }

    private Border VolumeView(bool showTitle, bool withSleep = false)
    {
        volumeLabel = Ui.Text(audio.Available ? $"{audio.Volume:0}%" : "Недоступно", 12, true);
        var speaker = Ui.Button("Звук", () => { if (page != Page.Audio) Open(Page.Audio); else audio.ToggleMute(false); }, Glyph.Volume);
        speaker.IsEnabled = audio.Available;
        volumeSlider = Ui.Slider("Системная громкость", 100, audio.Volume, audio.SetVolume);
        volumeSlider.IsEnabled = audio.Available;
        volumeSlider.Margin = new Thickness(8, 0, 9, 0);
        var controls = new DockPanel();
        if (withSleep)
        {
            var sleep = SleepButton();
            sleep.VerticalAlignment = VerticalAlignment.Center;
            var slot = new Border { Child = sleep, BorderBrush = Ui.Line, BorderThickness = new Thickness(1,0,0,0),
                Padding = new Thickness(10,0,0,0), Margin = new Thickness(12,0,0,0) };
            DockPanel.SetDock(slot, Dock.Right);
            controls.Children.Add(slot);
        }
        controls.Children.Add(speaker);
        controls.Children.Add(volumeLabel);
        controls.Children.Add(volumeSlider);
        DockPanel.SetDock(speaker, Dock.Left);
        DockPanel.SetDock(volumeLabel, Dock.Right);
        if (showTitle && prefs.AutoTiles && tileEditor == null)
            return Ui.Card(Ui.Stack(Ui.Text("Звук", 13, true), controls,
                Ui.Button("Устройства и микшер", () => Open(Page.Audio)).WithMargin(new Thickness(0, 6, 0, 0))), true);
        return Ui.Card(showTitle ? Ui.Stack(Ui.Text("Звук", 13, true), controls) : controls, true);
    }

    private FrameworkElement AudioView(bool full)
    {
        if (!full && prefs.AutoTiles && tileEditor == null) return VolumeView(true);
        var content = Ui.Stack(VolumeView(!full));
        if (!full)
        {
            content.Children.Add(Ui.Button("Устройства и микшер", () => Open(Page.Audio)).WithMargin(new Thickness(0, 0, 0, 7)));
            return content;
        }
        var playback = audio.Endpoints(DataFlow.Render);
        var capture = audio.Endpoints(DataFlow.Capture);
        var muteMic = MicrophoneButton(withLabel: true);
        content.Children.Add(Ui.Card(Ui.Stack(Columns(EndpointPicker("Общий выход Windows", audio.OutputId, playback),
            EndpointPicker("Микрофон", audio.InputId, capture), .5),
            Ui.Row(muteMic, Ui.Button("Обновить список", () => Open(Page.Audio))))));
        deviceList = Ui.Text("", 12, quiet: true);
        deviceList.TextWrapping = TextWrapping.Wrap;
        content.Children.Add(deviceList);
        var mixer = Ui.Stack(Ui.Text("Микшер приложений", 14, true));
        var sessions = audio.Mixer();
        var meters = new Dictionary<uint,ScaleTransform>();
        if (sessions.Length == 0)
            return PageBody(content, EmptyPage(Glyph.Volume, "Нет активных приложений", "Включите звук в приложении и обновите список."));
        var cards = new System.Windows.Controls.Primitives.UniformGrid
            { Columns = Math.Min(sessions.Length, prefs.DashboardWidth >= 810 ? 3 : 2) };
        mixer.Children.Add(cards);
        foreach (var app in sessions)
        {
            bool muted = app.Muted;
            Button mute = null!;
            mute = Ui.Button(muted ? "Включить" : "Заглушить", Toggle);
            void Toggle()
            {
                audio.MuteApp(app.Id, !muted);
                muted = !muted;
                mute.Content = muted ? "Включить" : "Заглушить";
                AutomationProperties.SetName(mute, mute.Content + " · " + app.Name);
            }
            var level = Ui.Text($"{app.Volume:0}%", 19, true);
            var slider = Ui.Slider(app.Name + " · громкость", 100, app.Volume, value =>
            {
                level.Text = $"{value:0}%";
                audio.SetAppVolume(app.Id, value);
            });
            slider.Width = 118;
            slider.LayoutTransform = new RotateTransform(-90);
            slider.Margin = new Thickness(0,0,12,0);
            DockPanel.SetDock(slider, Dock.Left);
            var info = Ui.Stack(MixerLabel(app), Ui.Split(level, mute).WithMargin(new Thickness(0,7,0,7)),
                AppOutputPicker(app, playback));
            var row = Ui.Stack(new DockPanel { Children = { slider, info } });
            var peak = new ScaleTransform(0,1);
            meters[app.Id] = peak;
            row.Children.Add(new Border { Background = Ui.Meter, Height = 2, RenderTransform = peak });
            cards.Children.Add(Ui.Card(row).WithMargin(new Thickness(3)));
        }
        if (meters.Count > 0)
        {
            var meter = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(240) };
            meter.Tick += (_,_) =>
            {
                var levels = audio.Peaks();
                foreach (var (pid,scale) in meters)
                {
                    double level = Math.Clamp(levels.GetValueOrDefault(pid),0,1);
                    if (Math.Abs(level-scale.ScaleX) < .001) continue;
                    scale.BeginAnimation(ScaleTransform.ScaleXProperty,new DoubleAnimation(level,TimeSpan.FromMilliseconds(150*MotionScale)));
                }
            };
            mixer.Loaded += (_,_) => meter.Start();
            mixer.Unloaded += (_,_) => meter.Stop();
        }
        return PageBody(content, Ui.Scroll(mixer));
    }

    private FrameworkElement AppOutputPicker(AppSession app, Endpoint[] devices)
    {
        var menu = Ui.Menu("", [], shortcutGroup: app.Name);
        menu.HorizontalAlignment = HorizontalAlignment.Stretch;
        var popup = menu.ContextMenu!;
        var actual = Ui.Text(app.Active ? "Сейчас играет через " + app.Output : "Пауза · " + app.Output, 11, quiet: true);
        actual.TextTrimming = TextTrimming.CharacterEllipsis;
        actual.ToolTip = actual.Text;
        void SetLabel(string? id, Endpoint[] outputs)
        {
            string label = id == null ? "По умолчанию" : outputs.FirstOrDefault(e =>
                string.Equals(e.Id, id, StringComparison.OrdinalIgnoreCase))?.Name ?? "Устройство отключено";
            menu.Content = label;
            menu.ToolTip = app.Name + " · " + label;
            AutomationProperties.SetName(menu, app.Name + " · Выход · " + label);
        }
        SetLabel(audio.AppOutput(app.Id), devices);
        void Populate(Endpoint[] outputs)
        {
            var selected = audio.AppOutput(app.Id);
            popup.Items.Clear();
            void Add(string? id, string name)
            {
                var item = new MenuItem { Header = name, IsChecked = string.Equals(selected, id, StringComparison.OrdinalIgnoreCase) };
                item.Click += async (_, _) =>
                {
                    if (!audio.RouteApp(app, id))
                    {
                        Feedback("Не удалось сменить выход. Обновите список приложений.");
                        return;
                    }
                    SetLabel(id, outputs);
                    actual.Text = "Переключение…";
                    await Task.Delay(750);
                    if (!menu.IsLoaded) return;
                    var current = audio.Mixer().FirstOrDefault(s => s.Id == app.Id);
                    string? expected = id ?? audio.OutputId;
                    actual.Text = current is { Active: true } ? "Сейчас играет через " + current.Output : "Выход сохранён";
                    if (current is { Active: true } && !string.Equals(current.OutputId, expected, StringComparison.OrdinalIgnoreCase))
                        actual.Text += " · Для смены выхода перезапустите воспроизведение";
                    actual.TextWrapping = TextWrapping.Wrap;
                };
                popup.Items.Add(item);
            }
            Add(null, "По умолчанию · " + (outputs.FirstOrDefault(d => d.Id == audio.OutputId)?.Name ?? "Windows"));
            foreach (var output in outputs) Add(output.Id, output.Name);
        }
        Populate(devices);
        popup.Opened += (_, _) => Populate(audio.Endpoints(DataFlow.Render));
        return Ui.Stack(menu, actual.WithMargin(new Thickness(1, 4, 0, 0)));
    }

    private FrameworkElement EndpointPicker(string label, string? selected, Endpoint[] endpoints)
    {
        var menu = Ui.Menu(endpoints.FirstOrDefault(e => e.Id == selected)?.Name ?? "Нет устройства", endpoints.Select(endpoint =>
            (endpoint.Name, (Action)(() =>
            {
                if (audio.Select(endpoint.Id)) Dispatcher.BeginInvoke(() => { if (opened && page == Page.Audio) Open(Page.Audio); }, DispatcherPriority.ApplicationIdle);
                else Feedback("Windows не удалось выбрать аудиоустройство.");
            }))), shortcutGroup: label);
        menu.MaxWidth = 360;
        menu.IsEnabled = endpoints.Length > 0;
        menu.HorizontalAlignment = HorizontalAlignment.Left;
        return Ui.Stack(Ui.Text(label, 11, quiet: true), menu).WithMargin(new Thickness(0, 0, 0, 6));
    }

    private void UpdateVolume()
    {
        updateLevel?.Invoke();
        if (microphoneIndicators.Count > 0)
        {
            var muted = audio.MicMuted;
            foreach (var update in microphoneIndicators) update(muted);
        }
        if (volumeSlider != null)
        {
            Ui.Set(volumeSlider, audio.Volume);
            volumeSlider.IsEnabled = audio.Available;
        }
        if (volumeLabel != null) volumeLabel.Text = audio.Available ? audio.Muted ? "Выкл." : $"{audio.Volume:0}%" : "Недоступно";
        UpdateDevices();
    }

    private void Feedback(string text)
    {
        noticeFeedback = text;
        if (feedback == null) return;
        if (text.Length > 0 && feedback.Text != text) SlideIn(feedback, 8);
        feedback.Text = text;
        feedback.Visibility = text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void UpdateLiveValues()
    {
        UpdateLyrics();
        UpdateTimer();
        UpdateVolume();
        if (clockDisplay != null)
        {
            var now = TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, Labels.Moscow);
            clockDisplay.Text = now.ToString("HH:mm");
            if (clockDate != null) clockDate.Text = now.ToString("dddd, d MMMM", Labels.Culture) + " · МСК";
        }
        if (seekSlider != null && seekTimes != null)
        {
            var (position, duration, _) = media.Timeline();
            bool meaningful = duration > TimeSpan.Zero;
            if (meaningful && seekDelay?.IsEnabled != true) Ui.Set(seekSlider, position.TotalSeconds / duration.TotalSeconds);
            seekSlider.IsEnabled = meaningful && media.CanSeek;
            seekTimes.Text = meaningful ? $"{FormatTime(position)}    /    −{FormatTime(duration - position)}" : "";
        }
    }

    private static string FormatTime(TimeSpan span) => span.TotalHours >= 1 ? span.ToString(@"h\:mm\:ss") : span.ToString(@"mm\:ss");
}

internal static class UiLayout
{
    internal static T WithMargin<T>(this T element, Thickness value) where T : FrameworkElement
    {
        element.Margin = value;
        return element;
    }
}
