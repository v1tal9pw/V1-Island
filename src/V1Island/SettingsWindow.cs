using System.Windows.Automation;
using System.Windows.Data;
using System.Windows.Interop;

namespace V1Island;

internal sealed partial class SettingsWindow : Window
{
    private readonly Preferences prefs;
    private readonly Extras extras;
    private readonly Action apply;
    private readonly TextBlock heading = Ui.Text("", 22, true);
    private readonly ScrollViewer scroller = Ui.Scroll(new Border());
    private readonly AppearancePreview preview;
    private readonly IslandWindow island;
    private readonly Button compactMenu;
    private readonly StackPanel menu = Ui.Stack();
    private readonly DispatcherTimer pending = new() { Interval = TimeSpan.FromMilliseconds(220) };
    internal static readonly string[] Sections = ["Основные", "Внешний вид", "Анимации", "Уведомления", "Виджеты", "Звук", "Горячие клавиши",
        "Мониторы", "Производительность", "О приложении", "Конфиги"];

    // Keep ID 3 for existing settings.3 shortcuts, but omit it from both navigation menus.
    private static readonly string[] SectionGlyphs = [Glyph.Settings, "\uE790", "\uE916", "\uE7F4", Glyph.Grid,
        Glyph.Volume, Glyph.Keyboard, Glyph.Monitor, "\uE9D9", "\uE946", "\uE8B7"];
    private static readonly int[] VisibleSections = [0, 10, 1, 2, 4, 5, 6, 7, 8, 9];

    internal SettingsWindow(Preferences prefs, Extras extras, Action apply, IslandWindow island)
    {
        (this.prefs, this.extras, this.apply) = (prefs, extras, apply);
        this.island = island;
        preview = new AppearancePreview(prefs, this, island);
        preview.TabChanged += ShowAppearance;
        SizeChanged += (_, _) => preview.FitWindow(ActualHeight);
        Title = "Настройки V1 Island";
        UseLayoutRounding = true;
        SnapsToDevicePixels = true;
        Width = 780;
        Height = 580;
        MinWidth = 485;
        MinHeight = 315;
        MaxHeight = Math.Max(315, SystemParameters.WorkArea.Height);
        ShowInTaskbar = true;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        SetResourceReference(BackgroundProperty,"WindowFill");
        SetResourceReference(ForegroundProperty,"Ink");
        SourceInitialized += (_, _) => Native.Acrylic(new WindowInteropHelper(this).Handle, false);
        pending.Tick += (_, _) => { pending.Stop(); apply(); };
        Closed += (_, _) => { if (pending.IsEnabled) { pending.Stop(); apply(); } };
        PreviewKeyDown += HandleSettingsKey;
        PreviewMouseRightButtonUp += (_, e) =>
        {
            if (sectionIndex != 6 && IslandWindow.ShortcutTarget(e, SettingsScope) is { } id)
                EditShortcut(id);
        };
        var brand = Ui.Text("V1 Island", 18, true).WithMargin(new Thickness(6, 0, 0, 18));
        DockPanel.SetDock(brand, Dock.Top);
        var sidebar = new DockPanel { Children = { brand, Ui.Scroll(menu) } };
        var nav = new Border
        {
            BorderThickness = new Thickness(0, 0, 1, 0),
            Padding = new Thickness(15, 20, 13, 12),
            Child = sidebar
        };
        nav.SetResourceReference(Border.BackgroundProperty,"CardFill");
        nav.SetResourceReference(Border.BorderBrushProperty,"Line");
        var main = new DockPanel { Margin = new Thickness(24, 21, 22, 15) };
        heading.Margin = new Thickness(0, 0, 0, 15);
        DockPanel.SetDock(heading, Dock.Top);
        main.Children.Add(heading);
        compactMenu = Ui.Menu(Sections[0], VisibleSections.Select(index => (Sections[index], (Action)(() => ShowSection(index)))), "");
        compactMenu.Margin = new Thickness(0, 0, 0, 10);
        DockPanel.SetDock(compactMenu, Dock.Top);
        main.Children.Add(compactMenu);
        var update = UpdateBanner();
        DockPanel.SetDock(update, Dock.Top);
        main.Children.Add(update);
        DockPanel.SetDock(preview, Dock.Top);
        main.Children.Add(preview);
        main.Children.Add(scroller);
        var columns = new Grid();
        columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(196) });
        columns.ColumnDefinitions.Add(new ColumnDefinition());
        columns.Children.Add(nav);
        columns.Children.Add(main);
        Grid.SetColumn(main, 1);
        void Adapt(double width)
        {
            bool small = width < 670;
            columns.ColumnDefinitions[0].Width = new GridLength(small ? 0 : 208);
            nav.Visibility = heading.Visibility = small ? Visibility.Collapsed : Visibility.Visible;
            compactMenu.Visibility = small ? Visibility.Visible : Visibility.Collapsed;
            main.Margin = small ? new Thickness(14, 12, 14, 8) : new Thickness(24, 21, 22, 15);
        }
        Adapt(Width);
        SizeChanged += (_, e) => Adapt(e.NewSize.Width);
        Content = columns;
        ShowSection(0);
    }

    internal void ShowWidgets() => ShowSection(4);

    internal void ShowAppearance(AppearanceTab tab)
    {
        preview.Tab = tab;
        ShowSection(1);
    }

    internal void ShowSection(int number)
    {
        if (number == 3) { ShowAppearance(AppearanceTab.Notices); return; }
        cancelRecording?.Invoke();
        sectionIndex = number;
        double offset = number == 4 && heading.Text == Sections[4] ? scroller.VerticalOffset : 0;
        preview.ShowSection(appearance: number == 1, showWidgets: number == 4);
        heading.Text = Sections[number];
        compactMenu.Content = heading.Text;
        AutomationProperties.SetName(compactMenu, heading.Text);
        foreach (MenuItem item in compactMenu.ContextMenu!.Items) item.IsChecked = Equals(item.Header, heading.Text);
        menu.Children.Clear();
        foreach (int i in VisibleSections)
        {
            int index = i;
            var button = Ui.Button(Sections[i], () => ShowSection(index));
            button.Margin = new Thickness(0, 0, 0, 4);
            button.HorizontalAlignment = HorizontalAlignment.Stretch;
            button.HorizontalContentAlignment = HorizontalAlignment.Left;
            button.MinHeight = 34;
            button.Background = button.BorderBrush = Brushes.Transparent;
            var icon = Ui.Icon(SectionGlyphs[i], 15, Ui.Muted);
            var title = Ui.Text(Sections[i], 12, i == number);
            if (i == number)
            {
                button.SetResourceReference(BackgroundProperty, "AccentFill");
                icon.SetResourceReference(TextBlock.ForegroundProperty,"AccentInk");
            }
            button.Content = new StackPanel { Orientation = Orientation.Horizontal,
                Children = { icon, title.WithMargin(new Thickness(10,0,0,0)) } };
            menu.Children.Add(button);
        }

        status = Ui.Text("", 12, quiet: true);
        status.TextWrapping = TextWrapping.Wrap;
        status.Margin = new Thickness(0, 6, 0, 0);
        scroller.Content = number switch
        {
            0 => General(),
            1 => Appearance(),
            2 => Animation(),
            4 => Widgets(),
            5 => Sound(),
            6 => Hotkeys(),
            7 => Monitors(),
            8 => Performance(),
            10 => Profiles(),
            _ => About()
        };
        if (scroller.Content is FrameworkElement section) section.VerticalAlignment = VerticalAlignment.Top;
        scroller.ScrollToVerticalOffset(offset);
    }

    private UIElement General()
    {
        var startup = Ui.Check("Запускать при входе в Windows", prefs.AutoStart, value =>
        {
            try { Native.AutoStart(value); prefs.AutoStart = value; apply(); Report(""); }
            catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
            {
                Report("Windows не разрешила изменить автозагрузку.");
            }
        });
        var destination = Ui.Menu(prefs.ClickTarget.Label, Labels.ClickDestinations.Select(item =>
            (item.Label, (Action)(() => { prefs.ClickPage = item.Page; apply(); }))), "");
        destination.MinHeight = 36;
        return Ui.Stack(Ui.Card(Ui.Stack(Ui.Text("По клику на остров", 15, true),
            Paragraph("Какой раздел открыть при нажатии на капсулу или карточку трека"), destination)),
            Ui.Card(Ui.Stack(startup,
            Toggle("Скрывать остров над полноэкранными приложениями", prefs.GameMode, v => prefs.GameMode = v),
            Toggle("Не беспокоить", prefs.DoNotDisturb, v => prefs.DoNotDisturb = v))),
            status);
    }

    private UIElement Appearance()
    {
        Button Option(string title, bool white)
        {
            var button = Ui.Button(title, () =>
            {
                if (prefs.WhiteTheme == white) return;
                prefs.WhiteTheme = white;
                apply();
                Native.Acrylic(new WindowInteropHelper(this).Handle, false);
                ShowSection(1);
            });
            bool selected = prefs.WhiteTheme == white;
            var swatch = new Border { Width = 17, Height = 17, CornerRadius = new CornerRadius(9),
                Background = white ? Brushes.White : Brushes.Black, BorderBrush = Ui.Muted, BorderThickness = new Thickness(1),
                Child = selected ? Ui.Icon("\uE73E",10,white ? Brushes.Black : Brushes.White) : null };
            button.Content = new StackPanel { Orientation = Orientation.Horizontal, Children = {
                swatch, Ui.Text(title,13,selected).WithMargin(new Thickness(8,0,0,0)) } };
            button.Height = 36;
            button.Margin = new Thickness(3);
            if (selected) button.BorderBrush = Ui.Ink;
            return button;
        }
        var themes = new System.Windows.Controls.Primitives.UniformGrid { Columns = 2,
            Children = { Option("Чёрная",false), Option("Белая",true) }, Margin = new Thickness(-3,0,-3,8) };
        if (preview.Tab is AppearanceTab.Track or AppearanceTab.Notices)
            return Ui.Stack(themes,NotificationSettings(preview.Tab == AppearanceTab.Track));
        var geometry = preview.Tab == AppearanceTab.Capsule ? Ui.Stack(
            Range("Масштаб капсулы", 65, 135, prefs.ScaleFor(IslandState.Compact) * 100, v => prefs.CapsuleZoom = v / 100, "%"),
            Range("Размер капсулы", 80, 130, prefs.CapsuleScale * 100, v => prefs.CapsuleScale = v / 100, "%"),
            Range("Скругление капсулы", 6, 32, prefs.CapsuleRadius, v => prefs.CapsuleRadius = v, " DIP")) : Ui.Stack(
            Toggle("Общая высота по самому высокому разделу", prefs.FixedPanel, v =>
            {
                prefs.FixedPanel = v;
                ShowSection(1);
            }),
            Range("Масштаб панели", 65, 135, prefs.ScaleFor(IslandState.Dashboard) * 100, v => prefs.PanelZoom = v / 100, "%"),
            Range("Скругление панели", 0, 48, prefs.Radius, v => prefs.Radius = v, " DIP"),
            Range(prefs.FixedPanel ? "Ширина всех разделов" : "Ширина большой панели", 600, 920, prefs.DashboardWidth, v => prefs.DashboardWidth = v, " DIP"),
            prefs.FixedPanel ? Paragraph("Высота рассчитывается при открытии. При смене раздела кнопки остаются на месте.")
                : Range(prefs.AutoTiles ? "Макс. высота большой панели" : "Высота большой панели", 360, 720, prefs.DashboardHeight, v => prefs.DashboardHeight = v, " DIP"));
        var layout = Ui.Stack(Ui.Card(geometry));
        if (preview.Tab == AppearanceTab.Capsule) layout.Children.Add(CapsuleButtons());
        return Ui.Stack(themes,layout,
            Ui.Text("Общие для капсулы и панели", 14, true),
            Ui.Card(Ui.Stack(
            Range("Насыщенность тонировки", 40, 100, prefs.Tint * 100, v => prefs.Tint = v / 100, "%"),
            Range("Яркость контура", 0, 160, prefs.GlassEdge * 100, v => prefs.GlassEdge = v / 100, "%"),
            Toggle("Полупрозрачное стекло", prefs.Acrylic, v => prefs.Acrylic = v))),
            status);
    }

    private UIElement Animation()
    {
        var names = new[] { "Плавная", "Пружина", "Быстрая" };
        var style = Ui.Menu("Кривая · " + names[(int)prefs.Transition], names.Select((name, index) =>
            (name, (Action)(() => { prefs.Transition = (TransitionStyle)index; apply(); }))), "Кривая · ");
        return Ui.Stack(Ui.Card(Ui.Stack(style,
            Toggle("Уменьшить движение",prefs.ReducedMotion,v=>prefs.ReducedMotion=v),
            Range("Общая длительность", 0, 180, prefs.Motion * 100, v => prefs.Motion = v / 100, "%"),
            Range("Раскрытие", 100, 650, prefs.OpenDuration, v => prefs.OpenDuration = v, " мс"),
            Range("Сворачивание", 100, 650, prefs.CloseDuration, v => prefs.CloseDuration = v, " мс"))),
            Ui.Card(Ui.Stack(
                Ui.Text("Наведение", 14, true),
                Range("Задержка появления", 0, 900, prefs.HoverDelay, v => prefs.HoverDelay = v, " мс"),
                Range("Задержка скрытия", 100, 1800, prefs.HideDelay, v => prefs.HideDelay = v, " мс"),
                Range("Ширина зоны наведения", 60, 300, prefs.RevealWidth, v => prefs.RevealWidth = v, " DIP"),
                Range("Глубина зоны наведения", 4, 36, prefs.RevealHeight, v => prefs.RevealHeight = v, " DIP"))));
    }

    private UIElement NotificationSettings(bool track)
    {
        var sizes = track ? Ui.Stack(
            Range("Размер карточки трека", 65, 160, prefs.TrackNoticeScale * 100, v => prefs.TrackNoticeScale = v / 100, "%"),
            Range("Ширина карточки трека при 100%", 270, 560, prefs.TrackNoticeWidth, v => prefs.TrackNoticeWidth = v, " DIP"),
            Range("Скругление карточки трека", 0, 56, prefs.TrackRadius, v => prefs.TrackRadius = v, " DIP")) : Ui.Stack(
            Range("Размер уведомлений", 65, 160, prefs.NoticeScale * 100, v => prefs.NoticeScale = v / 100, "%"),
            Range("Ширина уведомлений при 100%", 240, 560, prefs.NoticeWidth, v => prefs.NoticeWidth = v, " DIP"),
            Range("Скругление уведомлений", 0, 33, prefs.NoticeRadius, v => prefs.NoticeRadius = v, " DIP"));
        sizes.Children.Add(Range(track ? "Длительность показа трека" : "Длительность уведомлений",
            2, 4, prefs.DurationFor(track), v =>
            {
                if (track) prefs.TrackSeconds = v;
                else
                {
                    prefs.TrackSeconds ??= prefs.NoticeSeconds;
                    prefs.NoticeSeconds = v;
                }
            }, " с"));
        sizes.Children.Add(Ui.Button("Сбросить размеры", () =>
        {
            if (track)
            {
                prefs.TrackNoticeScale = 1;
                prefs.TrackNoticeWidth = 360;
                prefs.TrackRadius = 14;
            }
            else
            {
                prefs.NoticeScale = 1;
                prefs.NoticeWidth = 328;
                prefs.NoticeRadius = 14;
            }
            apply();
            ShowSection(1);
        }));
        var events = Ui.Stack(Ui.Text(track ? "Музыкальные события" : "События", 14, true));
        if (!track) events.Children.Add(Toggle("Показывать системные события на скрытом острове",prefs.WakeOnEvents,v=>prefs.WakeOnEvents=v));
        foreach (var category in Labels.Events.Where(name => (name == "Музыка") == track))
            events.Children.Add(Toggle(category, !prefs.SilentEvents.Contains(category), enabled =>
            {
                if (enabled) prefs.SilentEvents.Remove(category);
                else prefs.SilentEvents.Add(category);
            }));
        return Ui.Stack(Ui.Card(sizes), Ui.Card(events));
    }

    private UIElement Widgets()
    {
        prefs.Order = prefs.Order.Concat(Labels.Widgets).Distinct().Where(Labels.Widgets.Contains).ToList();
        var buttons = new System.Windows.Controls.Primitives.UniformGrid { Columns = 2 };
        foreach (var (destination, label, _) in IslandWindow.SortedTabs(prefs).Where(t => t.Page != Page.Dashboard))
        {
            var toggle = Toggle(label, !prefs.HiddenButtons.Contains(destination), enabled =>
            {
                if (enabled) prefs.HiddenButtons.Remove(destination);
                else prefs.HiddenButtons.Add(destination);
            });
            toggle.Margin = new Thickness(0, 3, 10, 3);
            var first = Ui.Button("В начало", () =>
            {
                prefs.BarOrder.Remove(destination);
                prefs.BarOrder.Insert(0, destination);
                apply();
                ShowSection(4);
            }, "\uE74A");
            buttons.Children.Add(Ui.Split(toggle, first));
        }
        var actions = new System.Windows.Controls.Primitives.UniformGrid { Columns = 2 };
        foreach (var (action, label) in Labels.QuickActions)
        {
            var toggle = Toggle(label, prefs.PinnedActions.Contains(action), enabled =>
            {
                if (enabled) prefs.PinnedActions.Add(action);
                else prefs.PinnedActions.Remove(action);
            });
            toggle.Margin = new Thickness(0, 3, 10, 3);
            actions.Children.Add(toggle);
        }
        var edit = Ui.Button("Редактировать положение плиток", () =>
        {
            if (pending.IsEnabled) { pending.Stop(); apply(); }
            island.EditTiles();
        });
        Ui.Primary(edit);
        var container = Ui.Stack(Ui.Card(Ui.Stack(Ui.Text("Домой",15,true),
            Toggle("Прежний экран с часами и быстрой заметкой",prefs.ClassicHome,v=>prefs.ClassicHome=v),
            Toggle("График нагрузки", prefs.ShowGraph, v => prefs.ShowGraph = v),
            Toggle("Регулятор громкости", prefs.ShowLevel, v => prefs.ShowLevel = v),
            Toggle("Панель избранного", prefs.ShowDock, v => prefs.ShowDock = v))),
            Ui.Card(Ui.Stack(
            Ui.Text("Автосортировка", 15, true),
            Toggle("Виджеты большой панели", prefs.AutoTiles, value => prefs.AutoTiles = value),
            Paragraph("Плитки выравниваются попарно. Общий размер разделов задаётся во вкладке «Внешний вид → Панель»."),
            Toggle("Плавающая навигация", prefs.AutoNavigation, value => prefs.AutoNavigation = value),
            Paragraph("Кнопки занимают всю ширину строки. Ручное перемещение плиток отключает автосортировку большой панели."))),
            edit.WithMargin(new Thickness(0, 0, 0, 10)), Ui.Card(Ui.Stack(Ui.Text("Плавающая навигация", 15, true),
            Paragraph("Стрелка переносит вкладку в начало. Повторный клик открывает виджеты."), buttons)),
            Ui.Card(Ui.Stack(Ui.Text("Закреплённые действия", 15, true),
                Paragraph("Отмеченные кнопки появятся в навигации, даже если скрыть виджет «Быстрые действия»."), actions)),
            Ui.Text("Виджеты большой панели", 15, true).WithMargin(new Thickness(2, 8, 0, 9)));
        for (int i = 0; i < prefs.Order.Count; ++i)
        {
            int index = i;
            var name = prefs.Order[i];
            bool left = IslandWindow.LeftColumn(prefs, name);
            var position = Ui.Button(left ? "Слева →" : "← Справа", () =>
            {
                prefs.AutoTiles = false;
                if (!prefs.OppositeColumn.Add(name)) prefs.OppositeColumn.Remove(name);
                apply();
                ShowSection(4);
            });
            var up = Ui.Button("Поднять " + name, () => Move(-1), "\uE70E");
            var down = Ui.Button("Опустить " + name, () => Move(1), "\uE70D");
            int Neighbor(int direction)
            {
                for (int next = index + direction; next >= 0 && next < prefs.Order.Count; next += direction)
                    if (IslandWindow.LeftColumn(prefs, prefs.Order[next]) == left) return next;
                return -1;
            }
            void Move(int direction)
            {
                int next = Neighbor(direction);
                if (next < 0) return;
                prefs.AutoTiles = false;
                (prefs.Order[index], prefs.Order[next]) = (prefs.Order[next], prefs.Order[index]);
                apply();
                ShowSection(4);
            }
            up.IsEnabled = Neighbor(-1) >= 0;
            down.IsEnabled = Neighbor(1) >= 0;
            var show = Toggle(name, !prefs.Hidden.Contains(name), value =>
            {
                if (value) prefs.Hidden.Remove(name);
                else prefs.Hidden.Add(name);
            });
            container.Children.Add(Ui.Card(Ui.Split(show, Ui.Row(position, up, down).WithMargin(new Thickness(8, 2, 0, 0))), true));
        }
        container.Children.Add(WeatherLocation());
        return container;
    }

    private Border WeatherLocation()
    {
        var name = Ui.Text("Прогноз · " + prefs.WeatherPlace.City, 14, true);
        var results = Ui.Stack();
        const string hint = "Название города";
        bool looking = false;
        var input = Ui.Entry(hint, query => _ = Find(query), 80);
        var search = Ui.Button("Найти", async () => await Find(input.Text));
        async Task Find(string query)
        {
            if (looking) return;
            query = query.Trim();
            results.Children.Clear();
            if (query.Length < 2) { results.Children.Add(Paragraph("Введите минимум два символа.")); return; }
            looking = true;
            results.Children.Add(Paragraph("Поиск…"));
            var places = await extras.FindPlaces(query);
            looking = false;
            results.Children.Clear();
            if (places is not { Length: > 0 })
            {
                results.Children.Add(Paragraph(places == null ? "Open-Meteo недоступен." : "Город не найден."));
                return;
            }
            foreach (var place in places) results.Children.Add(Ui.Button(place.Label, () =>
            {
                prefs.WeatherPlace = place;
                apply();
                preview.Refresh();
                name.Text = "Прогноз · " + place.City;
                results.Children.Clear();
            }).WithMargin(new Thickness(0, 3, 0, 0)));
        }
        return Ui.Card(Ui.Stack(name, Ui.InputRow(Ui.Hint(input, hint), search), results));
    }

    private UIElement Sound() => Ui.Card(Ui.Stack(Toggle("Сигнал по завершении таймера", prefs.TimerSound, v => prefs.TimerSound = v),
        Paragraph("Устройства, микрофон и микшер доступны в разделе «Микшер» острова.")));

    private TextBlock status = Ui.Text("", 12, quiet: true);
    private void Report(string message) => status.Text = message;
    private UIElement Monitors()
    {
        var screens = Wf.Screen.AllScreens;
        var entries = screens.Select((display, index) =>
            ($"Экран {index + 1} · {display.Bounds.Width} × {display.Bounds.Height}" + (display.Primary ? " · основной" : ""),
                (Action)(() => { prefs.Monitor = display.DeviceName; apply(); ShowSection(7); }))).ToList();
        entries.Insert(0, ("Следовать за основным экраном Windows", () => { prefs.Monitor = ""; apply(); ShowSection(7); }));
        int selected = Array.FindIndex(screens, s => s.DeviceName == prefs.Monitor);
        var picker = Ui.Menu(selected < 0 ? "Основной экран Windows" : entries[selected + 1].Item1, entries);
        return Ui.Card(Ui.Stack(picker,
            Range("Положение по горизонтали", 0, 100, prefs.Horizontal, v => prefs.Horizontal = v, "%"),
            Range("Ширина боковых изгибов", 0, 60, prefs.Flare, v => prefs.Flare = v, " DIP")));
    }

    private UIElement Performance() => Ui.Card(Ui.Stack(
        Toggle("Мониторинг компьютера", prefs.Hardware, v => prefs.Hardware = v),
        Paragraph("Датчики и сетевые счётчики обновляются, пока большой панели нужен виджет мониторинга.")));

    private Border UpdateBanner()
    {
        var title = Ui.Text("", 13, true);
        title.TextWrapping = TextWrapping.Wrap;
        title.SetBinding(TextBlock.TextProperty, new Binding(nameof(UpdateCheck.Caption)) { Source = island.Updates });
        var open = Ui.Button("Открыть на GitHub", () =>
        {
            const string url = UpdateCheck.Releases + "/latest";
            try { using var browser = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true }); }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
            { MessageBox.Show(this, $"Откройте страницу выпуска в браузере\n{url}", "V1 Island"); }
        });
        var row = new DockPanel();
        var dot = island.UpdateDot().WithMargin(new Thickness(0, 0, 8, 0));
        DockPanel.SetDock(open, Dock.Right);
        row.Children.Add(open);
        row.Children.Add(dot);
        row.Children.Add(title);
        var banner = Ui.Card(row, true);
        banner.SetResourceReference(Border.BackgroundProperty, "CardFill");
        banner.SetResourceReference(Border.BorderBrushProperty, "Line");
        banner.SetBinding(VisibilityProperty, new Binding(nameof(UpdateCheck.Indicator)) { Source = island.Updates });
        return banner;
    }

    private UIElement About()
    {
        var update = Paragraph("");
        update.SetBinding(TextBlock.TextProperty, new Binding(nameof(UpdateCheck.Status)) { Source = island.Updates });
        const string url = "https://www.donationalerts.com/r/v1tal99";
        var status = Paragraph("");
        status.Visibility = Visibility.Collapsed;
        var support = Ui.Button("Поддержать на DonationAlerts", () =>
        {
            try
            {
                using var browser = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true });
                status.Visibility = Visibility.Collapsed;
            }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
            {
                status.Text = $"Не удалось открыть браузер. Откройте ссылку вручную — {url}";
                status.Visibility = Visibility.Visible;
            }
        });
        support.ToolTip = url;
        support.HorizontalAlignment = HorizontalAlignment.Left;
        Ui.Primary(support);
        return Ui.Stack(
            Ui.Card(Ui.Stack(Ui.Text("V1 Island  1.1.12", 18, true),
                update, Paragraph("Проверяем новые выпуски на GitHub раз в четыре часа. Установка вручную."),
                Paragraph("Динамический остров для Windows 10 и 11. Музыка, время, заметки и управление звуком."),
                Paragraph("Escape сворачивает остров. Колесо над капсулой регулирует звук."))),
            Ui.Card(Ui.Stack(Ui.Text("Поддержать проект", 15, true),
                Paragraph("V1 Island всегда будет бесплатной. Если вам нравится приложение, вы можете поддержать его разработку добровольным донатом."),
                support, status)));
    }

    private static TextBlock Paragraph(string text)
    {
        var result = Ui.Text(text, 13, quiet: true);
        result.TextWrapping = TextWrapping.Wrap;
        result.Margin = new Thickness(0, 4, 0, 7);
        return result;
    }

    private CheckBox Toggle(string label, bool initial, Action<bool> update) => Ui.Check(label, initial, value =>
    {
        update(value);
        preview.Refresh();
        SaveSoon();
    });

    private StackPanel Range(string label, double min, double max, double value, Action<double> change, string unit)
    {
        var amount = Ui.Text($"{value:0.#}{unit}", 12, true);
        var slider = Ui.Slider(label, max - min, value - min, v =>
        {
            amount.Text = $"{v + min:0.#}{unit}";
            change(v + min);
            if (preview.IsVisible) preview.Refresh();
            SaveSoon();
        });
        return Ui.Stack(Ui.Split(Ui.Text(label, 13), amount), slider).WithMargin(new Thickness(0, 5, 0, 5));
    }

    private void SaveSoon() { pending.Stop(); pending.Start(); }
}
