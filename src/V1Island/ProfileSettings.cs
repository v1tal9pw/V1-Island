using Microsoft.Win32;
using System.Windows.Automation;
using System.Text.Json;

namespace V1Island;

internal sealed partial class SettingsWindow
{
    private const int ProfileSection = 10;
    private const string ProfileFilter = "Конфиг V1 Island (*.v1island)|*.v1island";

    private UIElement Profiles()
    {
        var library = island.ReadProfiles();
        var minimal = new IslandProfile("Минимум", IslandProfiles.Minimal());
        var expanded = new IslandProfile("Расширенный", IslandProfiles.Expanded());
        var current = IslandProfiles.Snapshot(prefs);
        var known = new[] { minimal, expanded }.Concat(library.Saved);
        bool Taken(string name) => known.Any(p => string.Equals(name, p.Name, StringComparison.OrdinalIgnoreCase));
        var active = known.FirstOrDefault(p => IslandProfiles.Matches(current, p.Layout));
        var nameBox = Ui.TryEntry("Название конфига", Save, IslandProfiles.NameLimit);

        void Refresh(string message)
        {
            ShowSection(ProfileSection);
            Report(message);
        }
        bool Try(Action action)
        {
            try { action(); return true; }
            catch (InvalidDataException ex) { Report(ex.Message); }
            catch (JsonException) { Report("Не удалось прочитать конфиг. Проверьте формат файла."); }
            catch (Microsoft.Data.Sqlite.SqliteException) { Report("Не удалось сохранить конфиги в базе."); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            { Report("Нет доступа к файлу. Проверьте путь и права доступа."); }
            return false;
        }
        void StoreList(List<IslandProfile> saved, string message)
        {
            island.SaveProfiles(library with { Saved = saved });
            Refresh(message);
        }
        bool Save(string value) => Try(() =>
        {
            var name = IslandProfiles.CleanName(value);
            if (Taken(name)) throw new InvalidDataException("Такое название уже есть. Выберите другое или обновите свой конфиг.");
            StoreList([new(name, IslandProfiles.Snapshot(prefs)), .. library.Saved], $"Сохранено · {name}");
        });
        void Use(IslandLayout layout, string name) => Try(() =>
        {
            pending.Stop();
            island.SwitchProfile(library, layout);
            Refresh($"Применено · {name}");
        });
        void Import() => Try(() =>
        {
            var dialog = new OpenFileDialog { Filter = ProfileFilter, Title = "Импорт конфига" };
            if (dialog.ShowDialog(this) != true) return;
            using var file = dialog.OpenFile();
            var profile = IslandProfiles.Import(file);
            var name = profile.Name;
            for (int i = 2; Taken(name); i++)
            {
                string suffix = $" ({i})";
                name = profile.Name[..Math.Min(profile.Name.Length, IslandProfiles.NameLimit - suffix.Length)] + suffix;
            }
            StoreList([profile with { Name = name }, .. library.Saved], $"Добавлен «{name}». Нажмите «Применить», чтобы переключиться.");
        });
        void Export(IslandProfile profile) => Try(() =>
        {
            var safeName = string.Concat(profile.Name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
            var dialog = new SaveFileDialog { Filter = ProfileFilter, DefaultExt = ".v1island", AddExtension = true,
                FileName = $"V1 Island - {safeName}.v1island", Title = $"Экспорт · {profile.Name}" };
            if (dialog.ShowDialog(this) != true) return;
            var bytes = IslandProfiles.Export(profile);
            using (var file = dialog.OpenFile()) file.Write(bytes);
            Report("Конфиг сохранён. Передайте файл .v1island через «Файлы» или мессенджер.");
        });
        bool Confirm(string message) => MessageBox.Show(this, message, "Конфиги", MessageBoxButton.YesNo,
            MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;

        Border Card(IslandProfile profile, string? description = null)
        {
            var layout = profile.Layout;
            bool matches = IslandProfiles.Matches(current, layout);
            var use = Ui.Button(matches ? "Применён" : "Применить", () => Use(layout, profile.Name));
            use.IsEnabled = !matches;
            if (!matches) Ui.Primary(use);
            var title = Ui.Text(profile.Name, 15, true);
            title.TextWrapping = TextWrapping.Wrap;
            title.VerticalAlignment = VerticalAlignment.Center;
            var actions = Ui.Row(Ui.Button("Экспорт", () => Export(profile)));
            if (description == null)
            {
                var theme = layout.WhiteTheme ? "Белая" : "Чёрная";
                description = $"{theme} тема · {layout.DashboardWidth:0} DIP · вкладок {IslandWindow.Tabs.Length - layout.HiddenButtons.Count} · виджетов {Labels.Widgets.Length - layout.Hidden.Count}";
                var update = Ui.Button("Обновить", () =>
                {
                    if (Confirm($"Заменить «{profile.Name}» текущими настройками?"))
                        Try(() => StoreList(library.Saved.Select(p => p == profile ? p with { Layout = IslandProfiles.Snapshot(prefs) } : p).ToList(),
                            $"Обновлено · {profile.Name}"));
                });
                update.IsEnabled = !matches;
                actions.Children.Add(update);
                actions.Children.Add(Ui.Button("Удалить", () =>
                {
                    if (Confirm($"Удалить «{profile.Name}» из списка? Текущие настройки сохранятся."))
                        Try(() => StoreList(library.Saved.Where(p => p != profile).ToList(), "Конфиг удалён."));
                }));
            }
            AutomationProperties.SetName(use, $"Применить · {profile.Name}");
            foreach (Button button in actions.Children)
                AutomationProperties.SetName(button, $"{button.Content} · {profile.Name}");
            return Ui.Card(Ui.Stack(Ui.Split(title, use), Paragraph(description), actions));
        }

        var save = Ui.Button("Сохранить", () => Save(nameBox.Text));
        var activeTitle = Ui.Text(active?.Name ?? "Свои настройки", 15, true);
        activeTitle.TextWrapping = TextWrapping.Wrap;
        var header = Ui.Stack(Ui.Split(activeTitle, Ui.Button("Импорт", Import)),
            Paragraph("Сохраните текущий вид, кнопки, виджеты и уведомления. Для обмена используйте «Экспорт». Личные данные остаются на ПК."),
            Ui.InputRow(Ui.Hint(nameBox, "Название нового конфига"), save));
        if (library.Previous is { } previous && !IslandProfiles.Matches(current, previous))
            header.Children.Add(Ui.Button("Вернуть предыдущие настройки", () => Use(previous, "Предыдущие настройки"))
                .WithMargin(new Thickness(0, 7, 0, 0)));
        header.Children.Add(status);
        var list = Ui.Stack(Ui.Card(header),
            Card(minimal, "Компактная панель с музыкой и громкостью. Под рукой таймер и файлы. Уведомления только о музыке и таймере."),
            Card(expanded, "Широкая панель со стеклом, все вкладки, график нагрузки, избранное и быстрые действия."));
        if (library.Saved.Count != 0)
            list.Children.Add(Ui.Text("Мои конфиги", 15, true).WithMargin(new Thickness(0, 6, 0, 8)));
        foreach (var profile in library.Saved) list.Children.Add(Card(profile));
        return list;
    }
}
