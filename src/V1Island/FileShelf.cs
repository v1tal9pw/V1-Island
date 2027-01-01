using System.Collections.Specialized;
using System.Runtime.InteropServices;
using System.Windows.Automation;

namespace V1Island;

internal sealed partial class IslandWindow
{
    private const int ShelfCapacity = 100;
    private const string FileGlyph = "\uE7C3";
    private static Brush DropRim => Ui.Accent;
    private string[] shelfFiles = [];
    private bool draggingShelfFiles;
    private Action? cancelShelfRename;
    private string? revealRenamedPath;

    private static FrameworkElement DropView()
    {
        var hint = Ui.Stack(Ui.Tile(FileGlyph, size: 38),
            Ui.Text("Отпустите файлы здесь", 16, true).WithMargin(new Thickness(0, 7, 0, 0)));
        hint.HorizontalAlignment = HorizontalAlignment.Center;
        hint.VerticalAlignment = VerticalAlignment.Center;
        return new Border { Background = Ui.Paint("AccentFill"), BorderBrush = DropRim,
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(11), Margin = new Thickness(7), Child = hint };
    }

    private FrameworkElement CompactWithShelf()
    {
        FrameworkElement content = CompactView();
        if (sleepDue.HasValue)
        {
            sleepBadge = new SleepBadge(shutdownWhenDue);
            UpdateSleepLabels();
            content = Ui.Split(content, sleepBadge);
        }
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        foreach (var item in prefs.SelectedCapsuleItems) buttons.Children.Add(CapsuleButton(item));
        if (prefs.ShowCapsuleFiles)
        {
            var shortcut = shelfFiles.Length == 0
                ? Ui.Button("Открыть полку файлов", () => Open(Page.Files), FileGlyph)
                : FileDragButton($"{shelfFiles.Length}", "Файлы на полке", shelfFiles, () => Open(Page.Files));
            shortcut.Padding = new Thickness(5, 0, 5, 0);
            shortcut.MinWidth = 28;
            shortcut.Margin = new Thickness(0, 0, 7, 0);
            shortcut.VerticalAlignment = VerticalAlignment.Center;
            buttons.Children.Add(shortcut);
        }
        if (buttons.Children.Count == 0) return content;
        return Ui.Split(content, buttons);
    }

    private UIElement FileShelfView()
    {
        var content = Ui.Stack();
        var heading = Ui.Stack(Ui.Text("Полка файлов", 17, true),
            Ui.Text(shelfFiles.Length == 0 ? "Передача по QR-коду" : "Перетащите файл в нужное приложение", 12, quiet: true));
        var icon = Ui.Tile(FileGlyph, size: 36);
        icon.Margin = new Thickness(0, 0, 10, 0);
        DockPanel.SetDock(icon, Dock.Left);
        var introduction = new DockPanel { Children = { icon, heading } };
        var receive = Ui.Button("На ПК · QR", () => Open(Page.Receive));
        var room = Ui.Button("Комната · QR", () => Open(Page.Room));
        room.ToolTip = "Обмен файлами между устройствами в одной сети";
        receive.ToolTip = "Принять файл с телефона на ПК";
        Ui.Primary(room);
        content.Children.Add(Ui.Card(Ui.Split(introduction, Ui.Row(Ui.Button("Снимок области", Screenshot, Glyph.Camera), receive, room))));
        if (shelfFiles.Length == 0)
        {
            var drop = EmptyPage(FileGlyph, "Перетащите файлы сюда",
                "Можно добавить и папки. Оригиналы останутся на месте.");
            drop.BorderBrush = Ui.Muted;
            return PageBody(content, drop);
        }
        var files = new Grid();
        int columns = shelfFiles.Length == 1 ? 1 : 2;
        for (int i = 0; i < columns; i++) files.ColumnDefinitions.Add(new ColumnDefinition());

        var all = FileDragButton("Перетащить все", "Перетащить или скопировать все файлы", shelfFiles, () => CopyShelfFiles(shelfFiles));
        var clear = Ui.Button("Очистить полку", () => UpdateShelf([]));
        content.Children.Add(Ui.Row(all, clear));
        foreach (string path in shelfFiles)
        {
            string name = Path.GetFileName(Path.TrimEndingDirectorySeparator(path));
            if (name.Length == 0) name = path;
            var file = FileDragButton(name, $"Перетащить или скопировать {name}", [path], () => CopyShelfFiles([path]));
            file.HorizontalAlignment = HorizontalAlignment.Stretch;
            file.ToolTip = path;
            var remove = Ui.Button($"Убрать с полки: {name}",
                () => UpdateShelf(shelfFiles.Where(item => !StringComparer.OrdinalIgnoreCase.Equals(item, path)).ToArray()), Glyph.Close);
            remove.Margin = new Thickness(5, 0, 0, 0);
            var pin = Ui.Button("Добавить в избранное", () => AddFavorite(path), "\uE734");
            pin.Margin = new Thickness(5, 0, 0, 0);
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, Children = { pin, remove } };
            var header = new Border { Child = Ui.Split(file, buttons) };
            var row = Ui.Stack(header);
            var exists = File.Exists(path);
            if (exists)
            {
                if (Path.GetExtension(path).Equals(".png", StringComparison.OrdinalIgnoreCase))
                {
                    var rename = Ui.Button($"Переименовать на диске: {name}", () => EditScreenshot(header, path), "\uE70F");
                    rename.Margin = new Thickness(5, 0, 0, 0);
                    buttons.Children.Insert(0, rename);
                    if (path == revealRenamedPath) row.Loaded += (_, _) => row.BringIntoView();
                }
                row.Children.Add(FileActions(path));
            }
            var card = Ui.Card(exists && IsShelfImage(path) ? WithShelfPreview(path, row) : row, true);
            int index = files.Children.Count;
            if (index % columns == 0) files.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Grid.SetRow(card, index / columns);
            Grid.SetColumn(card, index % columns);
            card.Margin = new Thickness(3);
            files.Children.Add(card);
        }
        revealRenamedPath = null;
        return PageBody(content, Ui.Scroll(files));
    }

    private void EditScreenshot(Border header, string path)
    {
        cancelShelfRename?.Invoke();
        var original = header.Child;
        var extension = Path.GetExtension(path);
        var input = new TextBox { Text = Path.GetFileNameWithoutExtension(path), MaxLength = 255 };
        AutomationProperties.SetName(input, "Имя снимка");
        void Cancel()
        {
            cancelShelfRename = null;
            header.Child = original;
            Feedback("");
        }
        void Save()
        {
            string name = input.Text.Trim();
            if (name.EndsWith(extension, StringComparison.OrdinalIgnoreCase)) name = name[..^extension.Length].TrimEnd();
            if (name.Length == 0 || name.EndsWith('.') || name.Length + extension.Length > 255 ||
                name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
                System.Text.RegularExpressions.Regex.IsMatch(name, @"^(CON|PRN|AUX|NUL|COM[0-9¹²³]|LPT[0-9¹²³]) *(?:\.|$)",
                    System.Text.RegularExpressions.RegexOptions.IgnoreCase))
            {
                Feedback("Введите допустимое имя файла Windows без пути.");
                input.Focus();
                return;
            }
            string target = Path.Combine(Path.GetDirectoryName(path)!, name + extension);
            if (path == target) { Cancel(); return; }
            if (!StringComparer.OrdinalIgnoreCase.Equals(path, target) && (File.Exists(target) || Directory.Exists(target)))
            {
                Feedback("Это имя уже занято. Выберите другое.");
                input.Focus();
                return;
            }
            try
            {
                RenameScreenshot(path, target);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or
                Microsoft.Data.Sqlite.SqliteException or System.Text.Json.JsonException)
            {
                Feedback("Не удалось переименовать снимок. Проверьте имя и доступ к файлу.");
                return;
            }
            revealRenamedPath = target;
            Render(animate: false);
            Feedback("Переименовано · " + Path.GetFileName(target));
        }
        var save = Ui.Button("Сохранить имя", Save, "\uE73E");
        Ui.Primary(save);
        var controls = new StackPanel { Orientation = Orientation.Horizontal,
            Children = { Ui.Text(extension, 12, quiet: true).WithMargin(new Thickness(5, 0, 8, 0)),
                save, Ui.Button("Отменить переименование", Cancel, Glyph.Close) } };
        input.PreviewKeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; Save(); } };
        header.Child = Ui.Split(input, controls);
        cancelShelfRename = Cancel;
        input.Focus();
        input.SelectAll();
        input.BringIntoView();
    }

    private void RenameScreenshot(string path, string target)
    {
        var match = StringComparer.OrdinalIgnoreCase;
        var paths = shelfFiles.Select(p => match.Equals(p, path) ? target : p).Distinct(match).ToArray();
        var favorites = Favorites();
        for (int i = 0; i < favorites.Count; i++)
        {
            var item = favorites[i];
            if (item.Website || !match.Equals(item.Target, path)) continue;
            favorites[i] = item with { Target = target,
                Name = item.Name == Path.GetFileName(path) ? Path.GetFileName(target) : item.Name };
        }
        File.Move(path, target, overwrite: false);
        try { store.WriteRenamedShelf(paths, favorites); }
        catch
        {
            File.Move(target, path, overwrite: false);
            throw;
        }
        shelfFiles = paths;
    }

    private Button FileDragButton(string label, string description, string[] paths, Action click)
    {
        var button = Ui.Button(label, click);
        button.Content = Ui.Text(label, 12, true);
        button.ToolTip = description;
        AutomationProperties.SetName(button, description);
        EnableFileDrag(button, paths);
        return button;
    }

    private void EnableFileDrag(Button button, string[] paths)
    {
        Point? start = null;
        button.PreviewMouseLeftButtonDown += (_, e) => start = e.GetPosition(this);
        button.PreviewMouseLeftButtonUp += (_, _) => start = null;
        button.PreviewMouseMove += (_, e) =>
        {
            if (e.LeftButton != MouseButtonState.Pressed || start is not { } origin || draggingShelfFiles) return;
            Point current = e.GetPosition(this);
            if (Math.Abs(current.X - origin.X) < SystemParameters.MinimumHorizontalDragDistance &&
                Math.Abs(current.Y - origin.Y) < SystemParameters.MinimumVerticalDragDistance) return;
            start = null;
            e.Handled = true;
            DragShelfFiles(button, paths);
        };
    }

    private void DragShelfFiles(Button source, string[] paths)
    {
        var available = ExistingPaths(paths);
        if (available.Length == 0)
        {
            Open(Page.Files);
            Feedback("Исходные файлы недоступны.");
            return;
        }
        var data = new DataObject();
        data.SetData(DataFormats.FileDrop, available, autoConvert: false);
        draggingShelfFiles = true;
        source.ReleaseMouseCapture();
        try { DragDrop.DoDragDrop(source, data, DragDropEffects.Copy); }
        finally { draggingShelfFiles = false; }
    }

    private void CopyShelfFiles(string[] paths)
    {
        var available = ExistingPaths(paths);
        if (available.Length == 0)
        {
            Feedback("Исходные файлы недоступны.");
            return;
        }
        try
        {
            var list = new StringCollection();
            list.AddRange(available);
            Clipboard.SetFileDropList(list);
            Feedback(available.Length == paths.Length ? "Скопировано. Теперь нажмите Ctrl+V." :
                $"Скопировано: {available.Length} из {paths.Length}. Теперь нажмите Ctrl+V.");
        }
        catch (ExternalException) { Feedback("Буфер обмена занят. Попробуйте ещё раз."); }
    }

    private void ShelfDragOver(object sender, DragEventArgs e)
    {
        if (!IsFileDrop(e)) return;
        e.Effects = draggingShelfFiles ? DragDropEffects.None : DragDropEffects.Copy;
        SetShelfDropHighlight(!draggingShelfFiles);
        e.Handled = true;
    }

    private void ShelfDrop(object sender, DragEventArgs e)
    {
        if (!IsFileDrop(e)) return;
        e.Handled = true;
        e.Effects = DragDropEffects.None;
        SetShelfDropHighlight(false);
        if (draggingShelfFiles) return;
        string[] paths;
        try { paths = e.Data.GetData(DataFormats.FileDrop, autoConvert: false) as string[] ?? []; }
        catch (ExternalException) { return; }
        paths = ExistingPaths(paths);
        if (paths.Length == 0) return;
        var merged = shelfFiles.Concat(paths).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (merged.Length > ShelfCapacity)
        {
            Dispatcher.BeginInvoke(() =>
            {
                Open(Page.Files);
                Feedback($"На полке помещается до {ShelfCapacity} элементов.");
            });
            return;
        }
        store.Write("file-shelf", merged);
        shelfFiles = merged;
        e.Effects = DragDropEffects.Copy;
        Dispatcher.BeginInvoke(() => Open(Page.Files));
    }

    private static bool IsFileDrop(DragEventArgs e) =>
        (e.AllowedEffects & DragDropEffects.Copy) != 0 && e.Data.GetDataPresent(DataFormats.FileDrop, autoConvert: false);

    private void SetShelfDropHighlight(bool active) =>
        glass.BorderBrush = active ? DropRim : GlassMaterial.Edge(prefs.GlassEdge);

    private void UpdateShelf(string[] paths)
    {
        store.Write("file-shelf", paths);
        shelfFiles = paths;
        Render(animate: false);
    }

    private static string[] ExistingPaths(IEnumerable<string> paths) => paths
        .Where(path => !string.IsNullOrEmpty(path) && Path.IsPathFullyQualified(path) && (File.Exists(path) || Directory.Exists(path)))
        .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
}
