using System.Windows.Automation;

namespace V1Island;

internal sealed partial class IslandWindow
{
    private FrameworkElement QuickNote()
    {
        const string hint = "Быстрая заметка, Enter — добавить";
        var entry = Ui.TryEntry(hint, text =>
        {
            if (!TryWrite(() => store.AddNote(text))) return false;
            noteIndex = store.Notes().Count - 1;
            Feedback("Заметка сохранена");
            return true;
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
        return PageBody(Ui.Row(notesTab, tasksTab).WithMargin(new Thickness(0,0,0,8)),
            tasksSelected ? TaskEditor() : NoteEditor());
    }

    private void NewNote()
    {
        if (!TryWrite(() => store.AddNote(""))) return;
        tasksSelected = false;
        noteQuery = "";
        noteIndex = store.Notes().Count - 1;
        Open(Page.Notes);
        Dispatcher.BeginInvoke(() => noteEditor?.Focus(), DispatcherPriority.Input);
    }

    private FrameworkElement NoteEditor()
    {
        var notes = store.Notes();
        for (int i = 0; i < notes.Count; i++)
            if (pendingNotes.TryGetValue(notes[i].Id, out var draft))
                notes[i] = notes[i] with { Text = draft };
        var add = Ui.Button("Новая заметка", NewNote);
        Ui.Primary(add);
        add.ToolTip = "Новая заметка · Ctrl + N";
        if (notes.Count == 0)
        {
            add.Content = "+  Новая заметка     Ctrl + N";
            add.MinHeight = 38;
            return EmptyPage(Glyph.Note, "Пока нет заметок", "Запишите идею или список дел. Текст сохраняется автоматически.", add);
        }
        noteIndex = Math.Clamp(noteIndex, 0, notes.Count - 1);
        var note = notes[noteIndex];
        var previous = Ui.Button("Предыдущая заметка", () => { --noteIndex; Open(Page.Notes); }, Glyph.Previous);
        var next = Ui.Button("Следующая заметка", () => { ++noteIndex; Open(Page.Notes); }, Glyph.Next);
        previous.IsEnabled = noteIndex > 0;
        next.IsEnabled = noteIndex < notes.Count - 1;
        var count = Ui.Text($"{noteIndex + 1} / {notes.Count}", 12, true);
        var editor = new TextBox { Text = note.Text, TextWrapping = TextWrapping.Wrap, AcceptsReturn = true, VerticalContentAlignment = VerticalAlignment.Top, MinHeight = 145, FontSize = 15, Padding = new Thickness(12), MaxLength = 4000,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(0, 5, 0, 8) };
        AutomationProperties.SetName(editor, "Текст заметки");
        noteEditor = editor;
        string[] labels = ["Без метки", "Голубая", "Зелёная", "Оранжевая", "Розовая"];
        Brush[] colors = [Ui.Line, Ui.Solid(220, 69, 160, 255), Ui.Solid(220, 63, 225, 175), Ui.Solid(220, 255, 164, 74), Ui.Solid(220, 239, 124, 188)];
        editor.BorderBrush = colors[Math.Clamp(note.Color, 0, colors.Length - 1)];
        var tag = Ui.Menu(labels[Math.Clamp(note.Color, 0, labels.Length - 1)], labels.Select((label, color) =>
            (label, (Action)(() => { if (TryWrite(() => store.ColorNote(note.Id, color))) Open(Page.Notes); }))));
        var delete = Ui.Button("Удалить", () =>
        {
            if (MessageBox.Show(this, "Удалить эту заметку?", Native.Title, MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            if (!TryWrite(() => store.DeleteNote(note.Id))) return;
            pendingNotes.Remove(note.Id);
            Open(Page.Notes);
        });
        var pinned = store.Read<HashSet<long>>("note-pins") ?? [];
        var pin = Ui.Button(pinned.Contains(note.Id) ? "Открепить" : "Закрепить", () =>
        {
            if (!pinned.Add(note.Id)) pinned.Remove(note.Id);
            if (!TryWrite(() => store.Write("note-pins",pinned)))
            {
                if (!pinned.Add(note.Id)) pinned.Remove(note.Id);
                return;
            }
            Open(Page.Notes);
        });
        var search = new TextBox { MaxLength = 100, Text = noteQuery };
        var results = Ui.Stack();
        int resultPage = 0;
        bool locate = true;
        void Find()
        {
            const int perPage = 3;
            results.Children.Clear();
            var matches = notes.Select((n,i)=>(n,i)).Where(p=>search.Text.Length == 0 ||
                p.n.Text.Contains(search.Text,StringComparison.CurrentCultureIgnoreCase)).OrderByDescending(p=>pinned.Contains(p.n.Id)).ToArray();
            int pages = (matches.Length + perPage - 1) / perPage;
            if (locate) resultPage = Math.Max(0, Array.FindIndex(matches, m => m.i == noteIndex)) / perPage;
            locate = false;
            if (matches.Length == 0) results.Children.Add(Ui.Text("Нет совпадений", 13, quiet:true));
            resultPage = Math.Clamp(resultPage, 0, Math.Max(0, pages - 1));
            foreach (var pair in matches.Skip(resultPage * perPage).Take(perPage))
            {
                string line = pair.n.Text.TrimStart().Split(['\r','\n'], 2)[0];
                if (string.IsNullOrWhiteSpace(line)) line = "Без названия";
                var item = Ui.Button((pinned.Contains(pair.n.Id) ? "★  " : "") + line[..Math.Min(56,line.Length)],
                    () => { noteIndex = pair.i; Open(Page.Notes); });
                var caption = Ui.Text(item.Content.ToString()!, 13, pair.i == noteIndex);
                caption.TextTrimming = TextTrimming.CharacterEllipsis;
                caption.Foreground = pair.i == noteIndex ? Ui.AccentInk : Ui.Ink;
                item.Content = caption;
                item.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                item.MinHeight = 46;
                item.Margin = new Thickness(0,0,0,5);
                if (pair.i == noteIndex) Ui.Primary(item);
                results.Children.Add(item);
            }
            if (pages <= 1) return;
            var back = Ui.Button("Предыдущая страница", () => { resultPage--; Find(); }, Glyph.Previous);
            var forward = Ui.Button("Следующая страница", () => { resultPage++; Find(); }, Glyph.Next);
            back.IsEnabled = resultPage > 0;
            forward.IsEnabled = resultPage + 1 < pages;
            results.Children.Add(Ui.Row(back, Ui.Text($"{resultPage + 1} / {pages}"), forward));
        }
        int editing = noteIndex;
        editor.TextChanged += (_, _) =>
        {
            notes[editing] = note with { Text = editor.Text };
            SaveNoteDraft(note.Id, editor.Text);
            Find();
        };
        search.TextChanged += (_, _) => { noteQuery = search.Text; resultPage = 0; Find(); };
        Find();
        var sidebar = Ui.Card(PageBody(Ui.Hint(search,"Поиск заметок").WithMargin(new Thickness(0,0,0,9)), results, add));
        var toolbar = Ui.Split(Ui.Row(previous, count, next), pin).WithMargin(new Thickness(0,0,0,8));
        var footer = Ui.Split(tag, delete.WithMargin(new Thickness(8,0,0,0))).WithMargin(new Thickness(0,8,0,0));
        return Columns(sidebar, PageBody(toolbar, editor, footer), .36);
    }

    private string noteQuery = "";
    private TextBox? noteEditor;
    private FrameworkElement TaskEditor()
    {
        var content = Ui.Stack();
        const string hint = "Новая задача, Enter — добавить";
        var entry = Ui.TryEntry(hint, text =>
        {
            if (!TryWrite(() => store.AddTask(text))) return false;
            Open(Page.Notes);
            return true;
        }, 500);
        content.Children.Add(Ui.Hint(entry, hint).WithMargin(new Thickness(0, 0, 0, 9)));

        var tasks = store.Tasks();
        var rows = Ui.Stack();
        if (tasks.Count == 0) return PageBody(content, EmptyPage("\uE73A","Задач пока нет","Введите задачу в поле сверху и нажмите Enter.",
            Ui.Button("Ввести задачу", () => entry.Focus())));
        int completed = tasks.Count(t => t.Done);
        var summary = Ui.Text("", 15, true);
        var bar = new Border { Background = Ui.Meter, RenderTransform = new ScaleTransform() };
        void Progress()
        {
            summary.Text = $"Выполнено {completed} из {tasks.Count}";
            ((ScaleTransform)bar.RenderTransform).ScaleX = (double)completed / tasks.Count;
        }
        Progress();
        content.Children.Add(Ui.Split(summary, Ui.Button("Удалить выполненные", () => { store.ClearTasks(); Open(Page.Notes); })));
        content.Children.Add(new Border { Background = Ui.Paint("TrackFill"), Height = 4, Child = bar, Margin = new Thickness(0,6,0,12) });
        for (int i = 0; i < tasks.Count; ++i)
        {
            var task = tasks[i];
            int index = i;
            var toggle = Ui.Check(task.Text, task.Done, done => { store.SetDone(task.Id, done); completed += done ? 1 : -1; Progress(); });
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
        return PageBody(content, rows);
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
