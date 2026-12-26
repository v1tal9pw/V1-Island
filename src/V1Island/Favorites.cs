using System.Diagnostics;
using Microsoft.Win32;

namespace V1Island;

internal sealed record Favorite(string Name, string Target, bool Website, Guid Id = default);

internal sealed partial class IslandWindow
{
    private bool choosingFavorite;
    private List<Favorite> Favorites()
    {
        var items = store.Read<List<Favorite>>("favorites") ?? [];
        // Stable identity keeps a binding attached through renames and reordering.
        if (items.Any(f => f.Id == Guid.Empty))
        {
            items = items.Select(f => f.Id == Guid.Empty ? f with { Id = Guid.NewGuid() } : f).ToList();
            store.Write("favorites", items);
        }
        return items;
    }

    private static bool Website(string text) => Uri.TryCreate(text, UriKind.Absolute, out var address)
        && address.Scheme is "http" or "https" && address.Host.Length != 0 && address.UserInfo.Length == 0;

    private void SaveFavorites(List<Favorite> items)
    {
        store.Write("favorites", items);
        if (opened && page is Page.Favorites or Page.Home) Render(animate: false);
    }

    private void AddFavorite(string target, bool website = false)
    {
        target = target.Trim();
        if (website)
        {
            if (!target.Contains("://") && !target.Contains(':')) target = "https://" + target;
            if (!Website(target)) { Feedback("Введите адрес сайта, например https://example.com"); return; }
            target = new Uri(target).AbsoluteUri;
        }
        else if (!Path.IsPathFullyQualified(target) || !(File.Exists(target) || Directory.Exists(target)))
        {
            Feedback("Файл или папка недоступны");
            return;
        }

        var items = Favorites();
        if (items.Any(f => f.Website == website && string.Equals(f.Target, target,
            website ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase)))
        {
            Feedback("Уже есть в избранном");
            return;
        }
        string name = website ? new Uri(target).Host : Path.GetFileName(Path.TrimEndingDirectorySeparator(target));
        if (name.Length == 0) name = target;
        if (!website && Path.GetExtension(name).ToLowerInvariant() is ".exe" or ".lnk")
            name = Path.GetFileNameWithoutExtension(name);
        items.Insert(0, new(name, target, website, Guid.NewGuid()));
        SaveFavorites(items);
        Feedback("Добавлено в избранное · " + name);
    }

    private void PickFavorite(bool folder)
    {
        choosingFavorite = true;
        try
        {
            if (folder)
            {
                var picker = new OpenFolderDialog { Title = "Выберите папку для избранного" };
                if (picker.ShowDialog(this) == true) AddFavorite(picker.FolderName);
            }
            else
            {
                var picker = new OpenFileDialog
                {
                    Title = "Добавить приложение, ярлык или файл",
                    Filter = "Приложения и ярлыки|*.exe;*.lnk|Все файлы|*.*",
                    DereferenceLinks = false, CheckFileExists = true
                };
                if (picker.ShowDialog(this) == true) AddFavorite(picker.FileName);
            }
        }
        catch (Exception ex) when (ex is IOException or System.ComponentModel.Win32Exception or InvalidOperationException)
        { Feedback("Не удалось открыть окно выбора"); }
        finally { choosingFavorite = false; }
    }

    private IslandCommand FavoriteCommand(Favorite item) =>
        new("favorite." + item.Id, "Запуск избранного", item.Name, () =>
        {
            var current = Favorites().FirstOrDefault(f => f.Id == item.Id);
            if (current != null) LaunchFavorite(current);
        });

    private void LaunchFavorite(Favorite item)
    {
        if (item.Website ? !Website(item.Target) :
            !Path.IsPathFullyQualified(item.Target) || !(File.Exists(item.Target) || Directory.Exists(item.Target)))
        {
            Feedback("Объект недоступен. Проверьте адрес или путь.");
            return;
        }
        try
        {
            using var process = Process.Start(new ProcessStartInfo(item.Target) { UseShellExecute = true });
            Collapse();
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException or InvalidOperationException or UnauthorizedAccessException)
        { Feedback("Windows не удалось открыть этот объект"); }
    }

    private Button FavoriteButton(Favorite item)
    {
        var button = Ui.Button(item.Name, () => LaunchFavorite(item));
        button.Content = Ui.Text(item.Name, 12, true);
        button.ToolTip = item.Target;
        return button;
    }

    private UIElement FavoritesView()
    {
        var items = Favorites();
        var list = Ui.Stack();
        var search = new TextBox { MaxLength = 256, ToolTip = "Поиск по названию или адресу" };
        System.Windows.Automation.AutomationProperties.SetName(search, "Поиск по избранному");
        search.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter || list.Children.Count != 1 || list.Children[0] is not Border match) return;
            if (match.Tag is Button launch)
            {
                e.Handled = true;
                launch.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            }
        };
        var url = Ui.Entry("Адрес сайта", text => AddFavorite(text, true), 2048);
        var add = Ui.Button("Добавить сайт", () => AddFavorite(url.Text, true));
        Ui.Primary(add);
        var header = Ui.Card(Ui.Stack(
            Ui.Split(Ui.Text("Избранное", 17, true), Ui.Row(
                Ui.Button("Приложение или файл", () => PickFavorite(false)),
                Ui.Button("Папка", () => PickFavorite(true)))),
            Ui.InputRow(Ui.Hint(url, "https://example.com"), add).WithMargin(new Thickness(0, 6, 0, 0))));
        void Filter()
        {
            list.Children.Clear();
            var query = search.Text.Trim();
            foreach (var item in items.Where(f => f.Name.Contains(query, StringComparison.OrdinalIgnoreCase)
                || f.Target.Contains(query, StringComparison.OrdinalIgnoreCase)))
            {
                var launch = FavoriteButton(item);
                launch.HorizontalContentAlignment = HorizontalAlignment.Left;
                var row = Ui.Stack();
                void Rename()
                {
                    var editor = new TextBox { Text = item.Name, MaxLength = 100 };
                    void Accept()
                    {
                        if (editor.Text.Trim() is not { Length: > 0 } name) return;
                        items[items.IndexOf(item)] = item with { Name = name };
                        SaveFavorites(items);
                    }
                    editor.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; Accept(); } };
                    row.Children.Clear();
                    row.Children.Add(Ui.Split(editor, Ui.Row(Ui.Button("Сохранить", Accept), Ui.Button("Отмена", Filter))
                        .WithMargin(new Thickness(8, 2, 0, 0))));
                    editor.Focus();
                    editor.SelectAll();
                }
                var first = Ui.Button("Переместить в начало", () =>
                {
                    items.Remove(item);
                    items.Insert(0, item);
                    SaveFavorites(items);
                }, "\uE74A");
                first.IsEnabled = items[0] != item;
                var remove = Ui.Button("Убрать из избранного", () => { items.Remove(item); Bind(FavoriteCommand(item), ""); SaveFavorites(items); }, Glyph.Close);
                var actions = Ui.Row(first, Ui.Button("Переименовать", Rename, "\uE70F"), remove);
                launch.VerticalAlignment = VerticalAlignment.Top;
                actions.Margin = new Thickness(7, 0, 0, 0);
                row.Children.Add(Ui.Split(launch, actions));
                row.Children.Add(Ui.Text(item.Target, 11, quiet: true).WithMargin(new Thickness(5, 3, 0, 0)));
                var card = Ui.Card(row, true);
                card.Tag = launch;
                list.Children.Add(card);
            }
            if (list.Children.Count == 0)
                list.Children.Add(EmptyPage("\uE734", items.Count == 0 ? "Здесь будет избранное" : "Нет совпадений",
                    items.Count == 0 ? "Добавьте файл, папку или ссылку. На полке можно нажать звезду." : "Попробуйте изменить запрос."));
            Ui.Paginate(list, 3);
        }
        search.TextChanged += (_, _) => Filter();
        Filter();
        return PageBody(Ui.Stack(header, Ui.Hint(search, "Поиск по названию или адресу").WithMargin(new Thickness(0, 0, 0, 8))), list);
    }
}
