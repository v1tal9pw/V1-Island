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
    private Border? timerLine;
    private int noteIndex;
    private bool tasksSelected;

    private void ResetViewReferences()
    {
        compactTimer = timerDisplay = timerCaption = clockDisplay = clockDate = volumeLabel = deviceList = weatherDisplay = hardwareDisplay = feedback = seekTimes = weatherIcon = null;
        volumeSlider = seekSlider = null;
        mediaHost = timerLine = batteryCard = null;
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

        return MicroLayout(Glyph.Home, "Открыть остров", Ui.Icon(Glyph.Arrow, 11, Ui.Muted), null);
    }

    private static Grid MicroLayout(string glyph, string title, FrameworkElement right, Track? track)
    {
        var left = track is { Art: not null } ? Cover(track, 26) : Ui.Tile(glyph, size: 23);
        left.Margin = new Thickness(0, 0, 9, 0);
        DockPanel.SetDock(left, Dock.Left);
        var labelRow = new DockPanel { LastChildFill = true };
        labelRow.Children.Add(left);
        labelRow.Children.Add(Ui.Text(title, 12, true));
        return Ui.Split(labelRow, right).WithMargin(new Thickness(9, 0, 11, 0));
    }

    private FrameworkElement NotificationView(Notice notice)
    {
        if (notice.Key == "track")
        {
            var current = media.Current;
            var art = Cover(current?.Title == notice.Title && current.Artist == notice.Detail ? current : null, 78);
            DockPanel.SetDock(art, Dock.Left);
            art.Margin = new Thickness(0, 0, 16, 0);
            var info = Ui.Stack(Ui.Text("Сейчас играет", 11, quiet: true),
                Ui.Text(notice.Title, 17, true).WithMargin(new Thickness(0, 4, 0, 2)),
                Ui.Text(notice.Detail, 13, quiet: true));
            info.VerticalAlignment = VerticalAlignment.Center;
            var card = new DockPanel { Margin = new Thickness(16, 0, 16, 0), Children = { art, info } };
            AutomationProperties.SetName(card, notice.Title + " " + notice.Detail);
            return card;
        }
        var icon = Ui.Tile(notice.Icon, size: 38);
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
            var baseLine = new Border { CornerRadius = new CornerRadius(2), Background = Ui.Solid(255, 54, 64, 82) };
            Grid.SetColumnSpan(baseLine, 2);
            line.Children.Add(baseLine);
            line.Children.Add(new Border { CornerRadius = new CornerRadius(2), Background = Ui.Accent });
            text.Children.Add(line);
        }
        text.VerticalAlignment = VerticalAlignment.Center;
        var view = new DockPanel { Margin = new Thickness(12, 0, 13, 0), Children = { icon, text } };
        AutomationProperties.SetName(view, notice.Title + " " + notice.Detail);
        return view;
    }

    private FrameworkElement PanelView()
    {
        var header = new DockPanel { LastChildFill = true, Margin = new Thickness(0, 0, 0, 11) };
        var controls = Ui.Row(Ui.Button("Настройки", OpenSettings, Glyph.Settings), Ui.Button("Свернуть", Collapse, Glyph.Close));
        DockPanel.SetDock(controls, Dock.Right);
        header.Children.Add(controls);
        var home = Ui.Button("Домой", () => Open(Page.Home));
        var player = Ui.Button("Плеер", () => Open(Page.Player));
        var files = Ui.Button("Файлы", () => Open(Page.Files));
        if (page == Page.Home) Ui.Primary(home);
        if (page == Page.Player) Ui.Primary(player);
        if (page == Page.Files) Ui.Primary(files);
        var nav = Ui.Row(player, home, files);
        if (page == Page.Files) nav.Children.Add(Ui.Button("Большая панель", () => Open(), Glyph.Grid));
        if (page == Page.Dashboard) nav.Children.Add(Ui.Text("Большая панель", 14, true).WithMargin(new Thickness(5, 0, 0, 4)));
        if (page == Page.Timer) nav.Children.Add(Ui.Text("Таймер", 14, true));
        if (page == Page.Notes) nav.Children.Add(Ui.Text("Заметки", 14, true));
        if (page == Page.Audio) nav.Children.Add(Ui.Text("Звук", 14, true));
        header.Children.Add(nav);

        var root = new DockPanel { Margin = new Thickness(14, 12, 14, 11) };
        DockPanel.SetDock(header, Dock.Top);
        root.Children.Add(header);
        feedback = Ui.Text(noticeFeedback ?? "", 11, quiet: true);
        feedback.Visibility = string.IsNullOrWhiteSpace(noticeFeedback) ? Visibility.Collapsed : Visibility.Visible;
        DockPanel.SetDock(feedback, Dock.Bottom);
        root.Children.Add(feedback);
        root.Children.Add(page == Page.Dashboard ? DashboardView() : Ui.Scroll(page switch
        {
            Page.Player => Ui.Stack(MediaCard(true), VolumeView(false)),
            Page.Timer => TimerView(true),
            Page.Notes => NotesView(),
            Page.Audio => AudioView(true),
            Page.Files => FileShelfView(),
            _ => HomeView()
        }));
        return root;
    }

    private StackPanel HomeView()
    {
        var home = Ui.Stack(MediaCard(false), TimerView(false), Ui.Card(QuickNote(), true), VolumeView(false));
        clockDisplay = Ui.Text("", 30, true);
        Typography.SetNumeralAlignment(clockDisplay, FontNumeralAlignment.Tabular);
        clockDate = Ui.Text("", 11, quiet: true);
        var clock = Ui.Stack(clockDisplay, clockDate);
        var more = Ui.Button("Ещё в большой панели  ↗", () => Open(Page.Dashboard));
        more.VerticalAlignment = VerticalAlignment.Center;
        home.Children.Add(Ui.Split(clock, more).WithMargin(new Thickness(3, 0, 0, 0)));
        return home;
    }

    internal static bool LeftColumn(Preferences options, string item) =>
        (item is "Музыка" or "Таймер" or "Заметки") != options.OppositeColumn.Contains(item);

    private Grid DashboardView()
    {
        var left = Ui.Stack();
        var right = Ui.Stack();
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(11) });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        Grid.SetColumn(right, 2);
        var scrollRight = Ui.Scroll(right);
        Grid.SetColumn(scrollRight, 2);
        grid.Children.Add(Ui.Scroll(left));
        grid.Children.Add(scrollRight);
        var ordered = prefs.Order.Concat(Labels.Widgets).Distinct().Where(name => !prefs.Hidden.Contains(name)).ToArray();
        foreach (string item in ordered)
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
                var column = LeftColumn(prefs, item) ? left : right;
                column.Children.Add(widget);
            }
        }
        right.Children.Add(Ui.Button("Настроить виджеты", OpenSettings));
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
        var cover = Cover(track, full ? 68 : 40);
        cover.Margin = new Thickness(0, 0, 10, 0);
        DockPanel.SetDock(cover, Dock.Left);
        heading.Children.Add(cover);

        var text = Ui.Stack(Ui.Text(track?.Title ?? "Нет активного трека", full ? 18 : 13, true),
            Ui.Text(track?.Artist is { Length: > 0 } artist ? artist : media.Failed ? "Медиасессии Windows недоступны" :
                track != null ? media.Selected?.SourceAppUserModelId ?? "" : "Запустите музыку в совместимом приложении", 11, quiet: true));
        text.VerticalAlignment = VerticalAlignment.Center;

        var toggle = Ui.Button(track?.Playing == true ? "Пауза" : "Воспроизвести", async () => await ControlMedia("toggle"),
            track?.Playing == true ? Glyph.Pause : Glyph.Play);
        toggle.IsEnabled = media.CanToggle;
        toggle.MinWidth = 34;
        if (track?.Playing == true) toggle.Background = accent;

        if (!full)
        {
            DockPanel.SetDock(toggle, Dock.Right);
            heading.Children.Add(toggle);
            heading.Children.Add(text);
            heading.MouseLeftButtonUp += (_, e) => { if (!toggle.IsMouseOver) { e.Handled = true; Open(Page.Player); } };
            return heading;
        }

        heading.Children.Add(text);
        content.Children.Add(heading);
        var (position, duration, _) = media.Timeline();
        seekSlider = Ui.Slider("Перемотка", 1, duration.TotalSeconds > 0 ? position.TotalSeconds / duration.TotalSeconds : 0, ScheduleSeek);
        seekSlider.IsEnabled = media.CanSeek && duration > TimeSpan.Zero;
        seekSlider.Margin = new Thickness(0, 8, 0, 0);
        seekSlider.Resources["Accent"] = accent;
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
        if (choices.Count > 1)
        {
            var menu = Ui.Menu("Медиаплеер", choices);
            menu.HorizontalAlignment = HorizontalAlignment.Left;
            content.Children.Add(menu);
        }
        return content;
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
        seekDelay = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(225) };
        seekDelay.Tick += async (sender, _) =>
        {
            ((DispatcherTimer)sender!).Stop();
            if (opened && page is Page.Player or Page.Dashboard) await ControlMedia("seek", fraction);
        };
        seekDelay.Start();
    }

    private async Task ControlMedia(string action, double fraction = 0)
    {
        if (!await media.Send(action, fraction) && opened) Feedback("Медиасессия не приняла команду.");
    }

    private void RefreshMediaCard()
    {
        if (mediaHost == null) return;
        var newCard = MediaContents(page is Page.Player or Page.Dashboard);
        mediaHost.Child = newCard;
        if (MotionScale > 0)
            newCard.BeginAnimation(OpacityProperty, new DoubleAnimation(.55, 1, TimeSpan.FromMilliseconds(180 * MotionScale)));
        UpdateLiveValues();
    }

    private Border TimerView(bool full)
    {
        timerDisplay = Ui.Text(countdown.State == null ? "00:00" : countdown.Display, full ? 44 : 15, true);
        Typography.SetNumeralAlignment(timerDisplay, FontNumeralAlignment.Tabular);
        timerCaption = Ui.Text("Таймер", full ? 13 : 11, quiet: true);
        if (!full)
        {
            var timer = Ui.Stack(timerCaption, timerDisplay);
            var button = Ui.Button("Открыть таймер", () => Open(Page.Timer), Glyph.Timer);
            var row = Ui.Split(timer, button);
            return Ui.Card(row, true);
        }

        timerLine = new Border { Height = 4, CornerRadius = new CornerRadius(2), Background = Ui.Accent, RenderTransformOrigin = new Point(0, 0),
            RenderTransform = new ScaleTransform(0, 1), VerticalAlignment = VerticalAlignment.Center };
        var progress = new Border { Background = Ui.Solid(255, 49, 58, 72), Height = 4, CornerRadius = new CornerRadius(2),
            Child = timerLine, Margin = new Thickness(0, 8, 0, 13) };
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

        return Ui.Card(Ui.Stack(timerCaption, timerDisplay, progress,
            Ui.Row(Ui.Button("+1 мин", countdown.AddMinute), timerPause, timerReset, timerCancel), presets,
            Ui.Split(Ui.Hint(custom, "Своя длительность, мин"), startCustom)));
    }

    private void UpdateTimer()
    {
        var current = countdown.State;
        if (compactTimer != null) compactTimer.Text = countdown.Display;
        if (timerDisplay != null) timerDisplay.Text = current == null ? page == Page.Timer ? "00:00" : "Готов к запуску" : countdown.Display;
        if (timerCaption != null) timerCaption.Text = current is { } clock
            ? (clock.Rest ? "Перерыв Pomodoro" : clock.Mode) + (clock.End == null ? " · пауза" : "") : "Таймер";
        if (timerPause != null)
        {
            timerPause.IsEnabled = timerReset!.IsEnabled = timerCancel!.IsEnabled = current != null;
            timerPause.Content = current?.End == null ? "Продолжить" : "Пауза";
            AutomationProperties.SetName(timerPause, (string)timerPause.Content);
        }
        if (timerLine?.RenderTransform is ScaleTransform progress)
        {
            double next = current is { Initial: > 0 } ? Math.Clamp(countdown.Remaining.TotalSeconds / current.Initial, 0, 1) : 0;
            if (Math.Abs(progress.ScaleX - next) > .0001)
                progress.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(next, TimeSpan.FromMilliseconds(150 * MotionScale)));
        }
    }

    private Border VolumeView(bool showTitle)
    {
        volumeLabel = Ui.Text(audio.Available ? $"{audio.Volume:0}%" : "Недоступно", 12, true);
        var speaker = Ui.Button("Звук", () => { if (page != Page.Audio) Open(Page.Audio); else audio.ToggleMute(false); }, Glyph.Volume);
        speaker.IsEnabled = audio.Available;
        volumeSlider = Ui.Slider("Системная громкость", 100, audio.Volume, audio.SetVolume);
        volumeSlider.IsEnabled = audio.Available;
        volumeSlider.Margin = new Thickness(8, 0, 9, 0);
        var controls = new DockPanel { Children = { speaker, volumeLabel, volumeSlider } };
        DockPanel.SetDock(speaker, Dock.Left);
        DockPanel.SetDock(volumeLabel, Dock.Right);
        return Ui.Card(showTitle ? Ui.Stack(Ui.Text("Звук", 13, true), controls) : controls, true);
    }

    private FrameworkElement AudioView(bool full)
    {
        var content = Ui.Stack(VolumeView(!full));
        if (!full) { content.Children.Add(Ui.Button("Устройства и микшер", () => Open(Page.Audio))); return content; }
        var playback = audio.Endpoints(DataFlow.Render);
        var capture = audio.Endpoints(DataFlow.Capture);
        var muteMic = Ui.Button("Выключить / включить микрофон", () => audio.ToggleMute(true));
        muteMic.IsEnabled = audio.InputAvailable;
        content.Children.Add(Ui.Card(Ui.Stack(EndpointPicker("Устройство вывода", audio.OutputId, playback),
            EndpointPicker("Микрофон", audio.InputId, capture),
            Ui.Row(muteMic, Ui.Button("Обновить список", () => Open(Page.Audio))))));
        deviceList = Ui.Text("", 12, quiet: true);
        deviceList.TextWrapping = TextWrapping.Wrap;
        content.Children.Add(deviceList);
        var mixer = Ui.Stack(Ui.Text("Микшер приложений", 14, true));
        var sessions = audio.Mixer();
        if (sessions.Length == 0) mixer.Children.Add(Ui.Text("На выбранном выходе нет аудиосеансов", 12, quiet: true));
        foreach (var (pid, name, volume) in sessions)
            mixer.Children.Add(Ui.Stack(Ui.Text(name, 12), Ui.Slider(name + " · громкость", 100, volume, value => audio.SetAppVolume(pid, value))));
        content.Children.Add(Ui.Card(mixer));
        return content;
    }

    private FrameworkElement EndpointPicker(string label, string? selected, Endpoint[] endpoints)
    {
        var menu = Ui.Menu(endpoints.FirstOrDefault(e => e.Id == selected)?.Name ?? "Нет устройства", endpoints.Select(endpoint =>
            (endpoint.Name, (Action)(() =>
            {
                if (audio.Select(endpoint.Id)) Dispatcher.BeginInvoke(() => { if (opened && page == Page.Audio) Open(Page.Audio); }, DispatcherPriority.ApplicationIdle);
                else Feedback("Windows не удалось выбрать аудиоустройство.");
            }))));
        menu.MaxWidth = 360;
        menu.IsEnabled = endpoints.Length > 0;
        menu.HorizontalAlignment = HorizontalAlignment.Left;
        return Ui.Stack(Ui.Text(label, 11, quiet: true), menu).WithMargin(new Thickness(0, 0, 0, 6));
    }

    private void UpdateVolume()
    {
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
        feedback.Text = text;
        feedback.Visibility = text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void UpdateLiveValues()
    {
        UpdateTimer();
        UpdateVolume();
        if (clockDisplay != null && clockDate != null)
        {
            var now = TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, Labels.Moscow);
            clockDisplay.Text = now.ToString("HH:mm");
            clockDate.Text = now.ToString("dddd, d MMMM", Labels.Culture) + " · МСК";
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
