using System.Windows.Automation;

namespace V1Island;

internal sealed partial class IslandWindow
{
    private FrameworkElement QuickNote()
    {
        const string hint = "Быстрая заметка, Enter — добавить";
        var entry = Ui.Entry(hint, text =>
        {
            store.AddNote(text);
            noteIndex = store.Notes().Count - 1;
            Feedback("Заметка сохранена");
        }, 4000);
        return Ui.Hint(entry, hint);
    }

    private FrameworkElement NotesSummary()
    {
        var count = Ui.Text($"Заметки · {store.Notes().Count}", 13, true);
        var open = Ui.Button("Открыть заметки и задачи", () => Open(Page.Notes), Glyph.Note);
        return Ui.Card(Ui.Stack(Ui.Split(count, open).WithMargin(new Thickness(0, 0, 0, 6)), QuickNote()));
    }

    private FrameworkElement NotesView()
    {
        var notesTab = Ui.Button("Заметки", () => { tasksSelected = false; Open(Page.Notes); });
        var tasksTab = Ui.Button("Задачи", () => { tasksSelected = true; Open(Page.Notes); });
        Ui.Primary(tasksSelected ? tasksTab : notesTab);
        return Ui.Stack(Ui.Row(notesTab, tasksTab), tasksSelected ? TaskEditor() : NoteEditor());
    }

    private void NewNote()
    {
        store.AddNote("");
        tasksSelected = false;
        noteIndex = store.Notes().Count - 1;
        Open(Page.Notes);
        Dispatcher.BeginInvoke(() => noteEditor?.Focus(), DispatcherPriority.Input);
    }

    private FrameworkElement NoteEditor()
    {
        var notes = store.Notes();
        var add = Ui.Button("Новая заметка", NewNote);
        if (notes.Count == 0) return Ui.Card(Ui.Stack(Ui.Text("Здесь будут ваши заметки", 13, quiet: true), Ui.Row(add)));
        noteIndex = Math.Clamp(noteIndex, 0, notes.Count - 1);
        var note = notes[noteIndex];
        var previous = Ui.Button("Предыдущая заметка", () => { --noteIndex; Open(Page.Notes); }, Glyph.Previous);
        var next = Ui.Button("Следующая заметка", () => { ++noteIndex; Open(Page.Notes); }, Glyph.Next);
        previous.IsEnabled = noteIndex > 0;
        next.IsEnabled = noteIndex < notes.Count - 1;
        var count = Ui.Text($"{noteIndex + 1} / {notes.Count}", 12, true);
        var editor = new TextBox { Text = note.Text, TextWrapping = TextWrapping.Wrap, AcceptsReturn = true, VerticalContentAlignment = VerticalAlignment.Top, Height = 145, MaxLength = 4000,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(0, 5, 0, 8) };
        AutomationProperties.SetName(editor, "Текст заметки");
        noteEditor = editor;
        editor.TextChanged += (_, _) => store.SaveNote(note.Id, editor.Text);
        string[] labels = ["Без метки", "Голубая", "Зелёная", "Оранжевая", "Розовая"];
        Brush[] colors = [Ui.Line, Ui.Solid(220, 69, 160, 255), Ui.Solid(220, 63, 225, 175), Ui.Solid(220, 255, 164, 74), Ui.Solid(220, 239, 124, 188)];
        editor.BorderBrush = colors[Math.Clamp(note.Color, 0, colors.Length - 1)];
        var tag = Ui.Menu(labels[Math.Clamp(note.Color, 0, labels.Length - 1)], labels.Select((label, color) =>
            (label, (Action)(() => { store.ColorNote(note.Id, color); Open(Page.Notes); }))));
        var delete = Ui.Button("Удалить", () =>
        {
            if (MessageBox.Show(this, "Удалить эту заметку?", Native.Title, MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            store.DeleteNote(note.Id);
            Open(Page.Notes);
        });
        var pinned = store.Read<HashSet<long>>("note-pins") ?? [];
        var pin = Ui.Button(pinned.Contains(note.Id) ? "Открепить" : "Закрепить", () =>
        {
            if (!pinned.Add(note.Id)) pinned.Remove(note.Id);
            store.Write("note-pins",pinned);
            Open(Page.Notes);
        });
        var search = new TextBox { MaxLength = 100 };
        var results = Ui.Stack();
        void Find()
        {
            results.Children.Clear();
            foreach (var pair in notes.Select((n,i)=>(n,i)).Where(p=>search.Text.Length == 0 ? pinned.Contains(p.n.Id) :
                p.n.Text.Contains(search.Text,StringComparison.CurrentCultureIgnoreCase)).OrderByDescending(p=>pinned.Contains(p.n.Id)).Take(3))
            {
                string line = pair.n.Text.ReplaceLineEndings(" ");
                results.Children.Add(Ui.Button($"{pair.i+1}   {line[..Math.Min(56,line.Length)]}",()=>{ noteIndex=pair.i; Open(Page.Notes); }));
            }
        }
        search.TextChanged += (_,_)=>Find();
        Find();
        return Ui.Card(Ui.Stack(Ui.Row(previous, count, next, add, pin), editor, Ui.Row(tag, delete), Ui.Hint(search,"Поиск · закреплённые заметки"),results));
    }

    private TextBox? noteEditor;
    private FrameworkElement TaskEditor()
    {
        var content = Ui.Stack();
        const string hint = "Новая задача, Enter — добавить";
        var entry = Ui.Entry(hint, text =>
        {
            store.AddTask(text);
            Open(Page.Notes);
        });
        content.Children.Add(Ui.Hint(entry, hint).WithMargin(new Thickness(0, 0, 0, 9)));

        var tasks = store.Tasks();
        var rows = Ui.Stack();
        content.Children.Add(rows);
        if (tasks.Count == 0) content.Children.Add(Ui.Text("Список задач пуст", 13, quiet: true));
        for (int i = 0; i < tasks.Count; ++i)
        {
            var task = tasks[i];
            int index = i;
            var toggle = Ui.Check(task.Text, task.Done, done => store.SetDone(task.Id, done));
            if (toggle.Content is TextBlock title) title.TextWrapping = TextWrapping.Wrap;
            string[] priorities = ["Обычный", "Средний", "Высокий"];
            var priority = Ui.Menu(priorities[task.Priority], priorities.Select((p, level) =>
                (p, (Action)(() => { store.SetPriority(task.Id, level); Open(Page.Notes); }))));
            var order = Ui.Menu("Порядок", Choices());
            IEnumerable<(string, Action)> Choices()
            {
                if (index > 0) yield return ("Поднять", () => { store.Swap(task, tasks[index - 1]); Open(Page.Notes); });
                if (index + 1 < tasks.Count) yield return ("Опустить", () => { store.Swap(task, tasks[index + 1]); Open(Page.Notes); });
            }
            order.IsEnabled = tasks.Count > 1;
            rows.Children.Add(Ui.Card(Ui.Stack(toggle, Ui.Row(priority, order)), true));
        }
        Ui.Paginate(rows, 3);
        if (tasks.Count > 0) content.Children.Add(Ui.Button("Удалить выполненные", () => { store.ClearTasks(); Open(Page.Notes); }));
        return content;
    }

    private Border BatteryView()
    {
        deviceList = Ui.Text("", 12, quiet: true);
        deviceList.TextWrapping = TextWrapping.Wrap;
        batteryCard = Ui.Card(Ui.Stack(Ui.Text("Заряд и устройства", 14, true), deviceList));
        return batteryCard;
    }

    private void UpdateDevices()
    {
        if (deviceList == null) return;
        var lines = new List<string>();
        if (page == Page.Dashboard)
        {
            if (system.Battery.Percent is { } level)
                lines.Add($"Компьютер · {level}%" + (system.Battery.Plugged == true ? " · от сети" : ""));
            foreach (var device in system.WirelessDevices)
                lines.Add(device.Name + (device.Battery is { } charge ? $" · {charge}%" : ""));
            if (batteryCard != null) batteryCard.Visibility = lines.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        else
        {
            if (system.Microphone.Count > 0) lines.Add("Микрофон · " + string.Join(", ", system.Microphone));
            if (system.Camera.Count > 0) lines.Add("Камера · " + string.Join(", ", system.Camera));
        }
        deviceList.Text = string.Join("\n", lines);
    }

    private Border WeatherView()
    {
        weatherDisplay = Ui.Text("Получаю прогноз…", 12, quiet: true);
        weatherDisplay.TextWrapping = TextWrapping.Wrap;
        if ((prefs.AutoTiles || prefs.FixedPanel) && tileEditor == null) ReserveLines(weatherDisplay, 3);
        weatherIcon = Ui.Icon(extras.Weather?.Icon ?? Glyph.Weather, 19, Ui.Accent);
        return Ui.Card(Ui.Stack(Ui.Split(Ui.Text(extras.Place.City, 14, true), weatherIcon),
            weatherDisplay));
    }

    private static Page? QuickPage(QuickAction action) => action switch
    {
        QuickAction.Favorites => Page.Favorites,
        QuickAction.Performance => Page.Performance,
        QuickAction.Sleep => Page.Sleep,
        _ => null
    };

    private Button QuickButton(QuickAction action, bool header = false)
    {
        if (QuickPage(action) is { } destination)
        {
            string label = Labels.QuickActions.First(item => item.Action == action).Label;
            var button = Ui.Button(label, () => Open(header && page == destination ? Page.Dashboard : destination));
            if (header && page == destination) button.ToolTip = "Вернуться к виджетам";
            return button;
        }
        if (action == QuickAction.Capture) return Ui.Button("Снимок", Screenshot);
        if (action == QuickAction.Quiet)
        {
            var toggle = Ui.Button(prefs.DoNotDisturb ? "Включить уведомления" : "Не беспокоить",
                ToggleDoNotDisturb, header && prefs.PinnedActions.Count >= 5 ? "\uE708" : null);
            if (prefs.DoNotDisturb) Ui.Primary(toggle);
            return toggle;
        }
        if (action == QuickAction.Microphone) return MicrophoneButton();
        return Ui.Button("Настройки звука Windows", OpenWindowsSound, Glyph.Volume);
    }

    private void OpenWindowsSound()
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("ms-settings:sound") { UseShellExecute = true }); }
        catch (System.ComponentModel.Win32Exception) { Feedback("Не удалось открыть настройки Windows."); }
    }

    private FrameworkElement QuickActions()
    {
        var shortcuts = Ui.Stack(Ui.Text("Быстрые действия", 14, true).WithMargin(new Thickness(0, 0, 0, 7)),
            Ui.Row(QuickButton(QuickAction.Quiet), QuickButton(QuickAction.Microphone), QuickButton(QuickAction.Sound),
                QuickButton(QuickAction.Favorites), QuickButton(QuickAction.Capture), QuickButton(QuickAction.Performance)),
            SleepButton());
        var favorites = Favorites();
        if (favorites.Count > 0)
        {
            var pinned = Ui.Row().WithMargin(new Thickness(0, 6, 0, 0));
            foreach (var item in favorites.Take(4))
            {
                var button = FavoriteButton(item);
                button.MaxWidth = 112;
                pinned.Children.Add(button);
            }
            shortcuts.Children.Add(pinned);
        }
        return Ui.Card(shortcuts);
    }

    private static void ReserveLines(TextBlock text, int lines)
    {
        text.LineHeight = 16;
        text.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
        text.MinHeight = lines * text.LineHeight;
    }

    private string? latestHardware;
    private Border HardwareView()
    {
        hardwareDisplay = Ui.Text(latestHardware ?? "Получаю данные…", 12, quiet: true);
        hardwareDisplay.TextWrapping = TextWrapping.Wrap;
        // The first sample has no CPU or network delta. Leave room for both from the start.
        if (tileEditor == null && (prefs.FixedPanel || page == Page.Dashboard && prefs.AutoTiles))
            ReserveLines(hardwareDisplay, File.Exists(Path.Combine(Environment.SystemDirectory, "nvidia-smi.exe")) ? 5 : 3);
        return Ui.Card(Ui.Stack(Ui.Text("Мониторинг", 14, true), hardwareDisplay));
    }

    private async Task RefreshExtras()
    {
        if (!opened || checkingExtras || (weatherDisplay == null && hardwareDisplay == null)) return;
        checkingExtras = true;
        try
        {
            if (weatherDisplay != null)
            {
                WriteWeather();
                await extras.LoadWeather();
                WriteWeather();
            }
            if (hardwareDisplay != null && TimeSpan.FromTicks(Environment.TickCount64 * TimeSpan.TicksPerMillisecond) >= nextTelemetry)
            {
                nextTelemetry = TimeSpan.FromMilliseconds(Environment.TickCount64 + 4000);
                string report = await extras.Hardware();
                latestHardware = report.Length == 0 ? "Датчики недоступны" : report;
                if (hardwareDisplay != null) hardwareDisplay.Text = latestHardware;
            }
        }
        catch (System.Net.NetworkInformation.NetworkInformationException)
        {
            if (hardwareDisplay != null) hardwareDisplay.Text = "Сетевые счётчики недоступны";
        }
        finally { checkingExtras = false; }
    }

    private void WriteWeather()
    {
        if (weatherDisplay == null) return;
        if (extras.Weather is not { } sample)
        {
            weatherDisplay.Text = extras.WeatherOffline ? "Прогноз недоступен. Кеш пока пуст." : "Получаю прогноз…";
            return;
        }
        if (weatherIcon != null) weatherIcon.Text = sample.Icon;
        var time = TimeZoneInfo.ConvertTime(sample.Saved, Labels.Moscow);
        weatherDisplay.Text = $"{sample.Temperature:+0;-0;0} °C · {sample.Condition}\nОщущается как {sample.Feels:+0;-0;0} °C\n"
            + (extras.WeatherOffline ? "Из кеша · " : "") + time.ToString("d MMM HH:mm", Labels.Culture) + " · Open-Meteo";
    }
}
