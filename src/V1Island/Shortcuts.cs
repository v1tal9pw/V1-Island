using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls.Primitives;

namespace V1Island;

internal sealed record IslandCommand(string Id, string Group, string Label, Action Run);

internal readonly record struct Chord(ModifierKeys Mods, Key Key)
{
    internal static bool ValidKey(Key key) => key is not (Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or
        Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin or Key.System or Key.None)
        && Enum.IsDefined(key) && KeyInterop.VirtualKeyFromKey(key) != 0;

    internal static bool Parse(string text, out Chord chord)
    {
        chord = default;
        var parts = text.Split('+', StringSplitOptions.TrimEntries);
        if (parts.Length < 2) return false;
        ModifierKeys mods = 0;
        foreach (var part in parts[..^1])
        {
            var mod = part.ToLowerInvariant() switch
            {
                "alt" => ModifierKeys.Alt, "ctrl" => ModifierKeys.Control,
                "shift" => ModifierKeys.Shift, "win" => ModifierKeys.Windows, _ => ModifierKeys.None
            };
            if (mod == 0 || (mods & mod) != 0) return false;
            mods |= mod;
        }
        var name = parts[^1];
        if (name.Length == 1 && char.IsAsciiDigit(name[0])) name = "D" + name;
        if (name.Length == 0 || !name.All(char.IsAsciiLetterOrDigit) || char.IsDigit(name[0]) || !Enum.TryParse<Key>(name, true, out var key) || !ValidKey(key)) return false;
        chord = new(mods, key);
        return true;
    }

    public override string ToString()
    {
        string key = Key is >= Key.D0 and <= Key.D9 ? Key.ToString()[1..] : Key.ToString();
        return (Mods.HasFlag(ModifierKeys.Control) ? "Ctrl+" : "") +
            (Mods.HasFlag(ModifierKeys.Alt) ? "Alt+" : "") +
            (Mods.HasFlag(ModifierKeys.Shift) ? "Shift+" : "") +
            (Mods.HasFlag(ModifierKeys.Windows) ? "Win+" : "") + key;
    }
}

internal sealed partial class IslandWindow
{
    private readonly Dictionary<int, (IslandCommand Command, Chord Chord)> registered = [];
    private int nextShortcutId;
    private string PanelScope => tileEditor != null ? "Редактор плиток" :
        page == Page.Room ? "Комната" : page == Page.Receive ? "Приём с телефона" : Labels.ClickDestinations.First(x => x.Page == page).Label;

    internal IEnumerable<IslandCommand> Commands()
    {
        const string main = "Остров", sound = "Звук", player = "Плеер", timer = "Таймеры", files = "Файлы и заметки";
        yield return new("toggle", main, "Открыть или свернуть остров", () => { if (opened) Collapse(); else Open(); });
        yield return new("hide", main, "Скрыть остров", Dismiss);
        yield return new("click", main, "Действие по клику на капсулу", () => Open(prefs.ClickTarget.Page));
        yield return new("settings", main, "Настройки", OpenSettings);
        yield return new("quiet", main, "Не беспокоить", ToggleDoNotDisturb);
        yield return new("capture", main, "Снимок области", Screenshot);
        yield return new("edit", main, "Редактировать плитки", EditTiles);
        foreach (var (target, label) in Labels.ClickDestinations)
            yield return new("page." + target, "Разделы", label, () => Open(target));
        yield return new("microphone", sound, "Включить или выключить микрофон", () => audio.ToggleMute(true));
        yield return new("mute", sound, "Включить или выключить звук", () => audio.ToggleMute(false));
        yield return new("louder", sound, "Громче на 5%", () => audio.SetVolume(audio.Volume + 5));
        yield return new("quieter", sound, "Тише на 5%", () => audio.SetVolume(audio.Volume - 5));
        yield return new("windowsSound", sound, "Настройки звука Windows", OpenWindowsSound);
        yield return new("play", player, "Воспроизведение / пауза", () => _ = ControlMedia("toggle"));
        yield return new("next", player, "Следующий трек", () => _ = ControlMedia("next"));
        yield return new("prev", player, "Предыдущий трек", () => _ = ControlMedia("prev"));
        yield return new("lyrics", player, "Найти текст в LRCLIB", () => { Open(Page.Player); _ = LoadLyrics(); });
        yield return new("autoPlayer", player, "Автоматический выбор плеера", () => media.Select(null));
        yield return new("room", files, "Локальная комната · QR", () => Open(Page.Room));
        yield return new("receive", files, "Принять с телефона · QR", () => Open(Page.Receive));
        yield return new("copyShelf", files, "Скопировать все файлы с полки", () => CopyShelfFiles(shelfFiles));
        yield return new("notes", files, "Список заметок", () => { tasksSelected = false; Open(Page.Notes); });
        yield return new("tasks", files, "Список задач", () => { tasksSelected = true; Open(Page.Notes); });
        yield return new("note", files, "Новая заметка", NewNote);
        yield return new("pauseTimer", timer, "Приостановить или продолжить таймер", countdown.Toggle);
        yield return new("minute", timer, "Добавить минуту", countdown.AddMinute);
        yield return new("reset", timer, "Сбросить таймер", countdown.Reset);
        yield return new("cancel", timer, "Отменить таймер", countdown.Cancel);
        foreach (int minutes in new[] { 1, 5, 10, 25 })
            yield return new("timer." + minutes, timer, $"Таймер на {minutes} мин", () => countdown.Start(minutes));
        yield return new("pomodoro", timer, "Pomodoro 25/5", () => countdown.Start(25, "Pomodoro"));
        yield return new("extendSleep", timer, "Таймер сна · добавить 5 минут", ExtendSleep);
        yield return new("cancelSleep", timer, "Таймер сна · отменить", CancelSleep);
        foreach (int minutes in new[] { 15, 30, 45, 60, 90 })
            yield return new("sleep." + minutes, timer, $"Пауза музыки через {minutes} мин", () =>
            {
                if (sleepDue == null) StartSleep(minutes, false);
                Open(Page.Sleep);
            });
        foreach (int i in Enumerable.Range(0, SettingsWindow.Sections.Length))
            yield return new("settings." + i, "Настройки", SettingsWindow.Sections[i], () =>
            {
                OpenSettings();
                settings?.ShowSection(i);
            });
        yield return new("settings.track", "Настройки", "Играет сейчас", () =>
        {
            OpenSettings();
            settings?.ShowAppearance(AppearanceTab.Track);
        });
        yield return new("exit", main, "Выход из V1 Island", () => Application.Current.Shutdown());
        foreach (var item in Favorites()) yield return FavoriteCommand(item);
        foreach (string id in prefs.Shortcuts.Keys.Where(IsLocal)) yield return LocalCommand(id);
    }

    internal string Binding(string id) => id == "toggle" ? prefs.Hotkey : prefs.Shortcuts.GetValueOrDefault(id, "");
    internal bool IsRegistered(string id) => IsLocal(id) || registered.Values.Any(x => x.Command.Id == id);
    private void RegisterShortcuts()
    {
        // The former notification controls now live in Appearance.
        const string oldScope = "local/Настройки · Уведомления/";
        foreach (var (id, value) in prefs.Shortcuts.Where(x => x.Key.StartsWith(oldScope, StringComparison.Ordinal)).ToArray())
        {
            var label = id[oldScope.Length..] switch
            {
                "Трек" => "Играет сейчас", "Другие" => "Уведомления", var name => name
            };
            prefs.Shortcuts.TryAdd("local/Настройки · Внешний вид/" + label, value);
            prefs.Shortcuts.Remove(id);
        }
        foreach (var action in Commands())
            if (!IsLocal(action.Id) && Chord.Parse(Binding(action.Id), out var chord))
                TryRegister(action, chord);
    }

    private bool TryRegister(IslandCommand action, Chord chord)
    {
        do { nextShortcutId = nextShortcutId % 0xbfff + 1; } while (registered.ContainsKey(nextShortcutId));
        if (!Native.RegisterHotKey(hwnd, nextShortcutId, (uint)chord.Mods | 0x4000,
            (uint)KeyInterop.VirtualKeyFromKey(chord.Key))) return false;
        registered.Add(nextShortcutId, (action, chord));
        return true;
    }

    internal string? Bind(IslandCommand command, string value)
    {
        if (value.Length == 0 && Binding(command.Id).Length == 0) return null;
        int previous = registered.FirstOrDefault(x => x.Value.Command.Id == command.Id).Key;
        if (value.Length > 0)
        {
            if (!Chord.Parse(value, out var chord)) return "Добавьте Ctrl, Alt, Shift или Win и одну клавишу.";
            var conflict = Commands().FirstOrDefault(c => c.Id != command.Id &&
                Chord.Parse(Binding(c.Id), out var other) && other == chord);
            if (conflict != null) return $"Уже назначено: {conflict.Label}";
            if (previous != 0 && registered[previous].Chord == chord) return null;
            if (!IsLocal(command.Id) && !TryRegister(command, chord))
                return "Сочетание занято или зарезервировано Windows.";
            value = chord.ToString();
        }
        if (previous != 0)
        {
            Native.UnregisterHotKey(hwnd, previous);
            registered.Remove(previous);
        }
        if (command.Id == "toggle") prefs.Hotkey = value;
        else if (value.Length == 0) prefs.Shortcuts.Remove(command.Id);
        else prefs.Shortcuts[command.Id] = value;
        store.Write("preferences", prefs);
        return null;
    }

    private void ReleaseShortcuts()
    {
        foreach (int id in registered.Keys) Native.UnregisterHotKey(hwnd, id);
        registered.Clear();
    }

    private void DispatchShortcut(int id)
    {
        if (!registered.TryGetValue(id, out var binding)) return;
        if (settings?.CaptureRegistered(binding.Chord) == true) return;
        Dispatcher.BeginInvoke(() =>
        {
            if (!stopping && !capturing && !choosingFavorite && !draggingShelfFiles && registered.ContainsKey(id))
                binding.Command.Run();
        });
    }

    internal static bool IsLocal(string id) => id.StartsWith("local/", StringComparison.Ordinal);
    internal static IslandCommand LocalCommand(string id) =>
        new(id, "Кнопки открытого окна", id[6..].Replace("//", "/").Replace("/", " · "), () => { });

    private static string ControlId(ButtonBase button, string scope)
    {
        string label = AutomationProperties.GetName(button);
        if (scope == "Буфер обмена" && label.StartsWith("rgb(")) label = "Скопировать RGB";
        if (scope == "Буфер обмена" && label.StartsWith("= ")) label = "Скопировать результат";
        return label.Length == 0 ? "" : $"local/{scope}/{label}";
    }

    internal static string? ShortcutTarget(MouseButtonEventArgs e, string scope)
    {
        if (Keyboard.Modifiers != ModifierKeys.Control) return null;
        for (var node = e.OriginalSource as DependencyObject; node is Visual; node = VisualTreeHelper.GetParent(node))
        {
            if (node is not ButtonBase button || button is not (Button or CheckBox)) continue;
            var id = ControlId(button, scope);
            if (id.Length == 0) break;
            e.Handled = true;
            return id;
        }
        return null;
    }

    private static string MenuId(string scope, ContextMenu menu, MenuItem item) =>
        $"local/{scope}/Меню/{menu.Tag}/{item.Header}";

    internal static void AssignMenuShortcut(Button owner, ContextMenu menu, MouseButtonEventArgs e)
    {
        if (Keyboard.Modifiers != ModifierKeys.Control || e.OriginalSource is not DependencyObject origin ||
            ItemsControl.ContainerFromElement(menu, origin) is not MenuItem item) return;
        e.Handled = true;
        menu.IsOpen = false;
        if (Window.GetWindow(owner) is SettingsWindow options)
            options.EditShortcut(MenuId(options.SettingsScope, menu, item));
        else if (Window.GetWindow(owner) is IslandWindow island)
        {
            var id = MenuId(island.PanelScope, menu, item);
            island.OpenSettings();
            island.settings?.EditShortcut(id);
        }
    }

    private static IEnumerable<ButtonBase> Buttons(DependencyObject root)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var node = VisualTreeHelper.GetChild(root, i);
            if (node is UIElement { IsVisible: false }) continue;
            if (node is ButtonBase button) yield return button;
            else foreach (var child in Buttons(node)) yield return child;
        }
    }

    internal bool HandleLocalShortcut(KeyEventArgs e, string scope, DependencyObject root)
    {
        if (Keyboard.Modifiers == ModifierKeys.None) return false;
        var chord = new Chord(Keyboard.Modifiers, e.Key == Key.System ? e.SystemKey : e.Key);
        var id = prefs.Shortcuts.FirstOrDefault(x => x.Key.StartsWith($"local/{scope}/", StringComparison.Ordinal)
            && Chord.Parse(x.Value, out var saved) && saved == chord).Key;
        if (id == null) return false;
        if (id.StartsWith($"local/{scope}/Меню/", StringComparison.Ordinal))
        {
            var choices = (from button in Buttons(root)
                           where button.IsEnabled && button.ContextMenu != null
                           from item in button.ContextMenu.Items.OfType<MenuItem>()
                           where item.IsEnabled && MenuId(scope, button.ContextMenu, item) == id
                           select (button, item)).ToList();
            if (choices.Count == 0) return false;
            e.Handled = true;
            if (e.IsRepeat) return true;
            var choice = choices.Count == 1 ? choices[0].item :
                choices.FirstOrDefault(x => x.button.IsMouseOver || x.button.IsKeyboardFocusWithin).item;
            choice?.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, choice));
            return true;
        }
        var matches = Buttons(root).Where(b => ControlId(b, scope) == id).ToList();
        if (matches.Count == 0) return false;
        e.Handled = true;
        if (e.IsRepeat) return true;
        var target = matches.Count == 1 ? matches[0] :
            matches.FirstOrDefault(b => b.IsMouseOver) ?? matches.FirstOrDefault(b => b.IsKeyboardFocusWithin);
        if (target == null)
        {
            Feedback("Наведите курсор на нужную кнопку");
            return true;
        }
        if (!target.IsEnabled) return true;
        if (target is CheckBox check) check.IsChecked = check.IsChecked != true;
        else if (target is Button button) ((IInvokeProvider)new ButtonAutomationPeer(button)).Invoke();
        return true;
    }
}

internal sealed partial class SettingsWindow
{
    private int sectionIndex;
    internal string SettingsScope => "Настройки · " + Sections[sectionIndex];
    private Action<Chord>? recording;
    private Action? cancelRecording;
    private string? requestedShortcut;

    internal void EditShortcut(string id)
    {
        requestedShortcut = id;
        ShowSection(6);
    }

    internal bool CaptureRegistered(Chord chord)
    {
        if (!IsActive || recording == null) return false;
        recording(chord);
        return true;
    }

    private void HandleSettingsKey(object sender, KeyEventArgs e)
    {
        if (recording != null)
        {
            e.Handled = true;
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (key == Key.Escape) { cancelRecording?.Invoke(); return; }
            if (!e.IsRepeat && Chord.ValidKey(key)) recording(new Chord(Keyboard.Modifiers, key));
            return;
        }
        if (island.HandleLocalShortcut(e, SettingsScope, this)) return;
        if (e.Key == Key.Escape) Close();
    }

    private UIElement Hotkeys()
    {
        var commands = island.Commands().ToList();
        if (requestedShortcut is { } id && commands.All(c => c.Id != id))
            commands.Insert(0, IslandWindow.LocalCommand(id));
        var search = new TextBox { MaxLength = 100 };
        AutomationProperties.SetName(search, "Поиск действия");
        var list = Ui.Stack();
        var assigned = Ui.Check("Только назначенные", false, _ => { });
        var manual = Ui.Check("Ввод вручную", false, _ => { });
        var content = Ui.Stack(Paragraph("Нажмите «Назначить» или текущее сочетание. Используйте Ctrl, Alt, Shift или Win и клавишу. Esc отменяет запись."),
            Paragraph("Ctrl + правый клик по кнопке, переключателю или пункту меню назначает сочетание для открытого раздела. Если кнопки повторяются, наведите курсор на нужную."),
            Ui.Hint(search, "Поиск действия"), Ui.Row(assigned, manual), list);
        void Filter()
        {
            cancelRecording?.Invoke();
            list.Children.Clear();
            string query = search.Text.Trim();
            foreach (var group in commands.Where(c =>
                (assigned.IsChecked != true || island.Binding(c.Id).Length > 0) &&
                $"{c.Group} {c.Label} {island.Binding(c.Id)}".Contains(query, StringComparison.OrdinalIgnoreCase)).GroupBy(c => c.Group))
            {
                var rows = Ui.Stack(Ui.Text(group.Key, 14, true).WithMargin(new Thickness(0, 0, 0, 6)));
                foreach (var command in group)
                {
                    var label = Ui.Text(command.Label, 13);
                    label.TextWrapping = TextWrapping.Wrap;
                    var message = Ui.Text("", 11, quiet: true);
                    message.TextWrapping = TextWrapping.Wrap;
                    var bind = Ui.Button("Назначить", () => { });
                    bind.MinWidth = 105;
                    var clear = Ui.Button("Снять сочетание · " + command.Label, () =>
                    {
                        cancelRecording?.Invoke();
                        island.Bind(command, "");
                        if (IslandWindow.IsLocal(command.Id)) commands.Remove(command);
                        Filter();
                    }, Glyph.Close);
                    var buttons = Ui.Row(bind, clear);
                    var row = Ui.Stack(Ui.Split(label, buttons), message)
                        .WithMargin(new Thickness(0, 3, 0, 3));
                    rows.Children.Add(row);
                    void Update(string? hint = null)
                    {
                        var value = island.Binding(command.Id);
                        bind.Content = value.Length > 0 ? value : "Назначить";
                        AutomationProperties.SetName(bind, "Назначить · " + command.Label);
                        clear.IsEnabled = value.Length > 0;
                        message.Text = hint ?? (value.Length > 0 && !island.IsRegistered(command.Id)
                            ? "Сочетание недоступно. Назначьте другое." : "");
                        message.Visibility = message.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
                    }
                    void Stop()
                    {
                        recording = null;
                        cancelRecording = null;
                        Update();
                    }
                    void Begin()
                    {
                        cancelRecording?.Invoke();
                        cancelRecording = Stop;
                        bind.Focus();
                        bind.Content = "Нажмите клавиши…";
                        recording = chord =>
                        {
                            string? error = island.Bind(command, chord.ToString());
                            if (error == null) { Stop(); return; }
                            message.Text = error;
                            message.Visibility = Visibility.Visible;
                            row.BringIntoView();
                        };
                        row.BringIntoView();
                    }
                    bind.Click += (_, _) => Begin();
                    bind.LostKeyboardFocus += (_, _) => { if (cancelRecording == Stop) Stop(); };
                    Update();
                    if (manual.IsChecked == true)
                    {
                        var field = new TextBox { Width = 135, Text = island.Binding(command.Id),
                            ToolTip = "Например, Ctrl+Alt+I", MaxLength = 48 };
                        AutomationProperties.SetName(field, "Сочетание · " + command.Label);
                        void Save()
                        {
                            var error = island.Bind(command, field.Text.Trim());
                            if (error == null)
                            {
                                field.Text = island.Binding(command.Id);
                                Update("Сохранено");
                            }
                            else Update(error);
                        }
                        field.PreviewKeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; Save(); } };
                        buttons.Children.Remove(bind);
                        buttons.Children.Insert(0, field);
                        buttons.Children.Insert(1, Ui.Button("Сохранить · " + command.Label, Save, "\uE73E"));
                    }
                    if (command.Id == requestedShortcut)
                    {
                        requestedShortcut = null;
                        bind.Loaded += (_, _) => { if (bind.IsVisible && sectionIndex == 6) Begin(); };
                    }
                }
                list.Children.Add(Ui.Card(rows));
            }
            if (list.Children.Count == 0) list.Children.Add(Paragraph("Нет подходящих действий"));
        }
        search.TextChanged += (_, _) => Filter();
        manual.Checked += (_, _) => Filter();
        manual.Unchecked += (_, _) => Filter();
        assigned.Checked += (_, _) => Filter();
        assigned.Unchecked += (_, _) => Filter();
        Filter();
        return content;
    }
}
