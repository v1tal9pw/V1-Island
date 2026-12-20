using System.Collections.Specialized;
using System.Runtime.InteropServices;
using System.Windows.Automation;

namespace V1Island;

internal sealed partial class IslandWindow
{
    private const int ShelfCapacity = 100;
    private const string FileGlyph = "\uE7C3";
    private static readonly Brush DropRim = Ui.Solid(245, 133, 198, 255);
    private string[] shelfFiles = [];
    private bool draggingShelfFiles;

    private static FrameworkElement DropView()
    {
        var hint = Ui.Stack(Ui.Tile(FileGlyph, size: 38),
            Ui.Text("Отпустите файлы здесь", 16, true).WithMargin(new Thickness(0, 7, 0, 0)));
        hint.HorizontalAlignment = HorizontalAlignment.Center;
        hint.VerticalAlignment = VerticalAlignment.Center;
        return new Border { Background = Ui.Solid(30, 95, 159, 255), BorderBrush = DropRim,
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(11), Margin = new Thickness(7), Child = hint };
    }

    private FrameworkElement CompactWithShelf()
    {
        var shortcut = shelfFiles.Length == 0
            ? Ui.Button("Открыть полку файлов", () => Open(Page.Files), FileGlyph)
            : FileDragButton($"{shelfFiles.Length}", "Файлы на полке", shelfFiles, () => Open(Page.Files));
        shortcut.Padding = new Thickness(5, 0, 5, 0);
        shortcut.MinWidth = 28;
        shortcut.Margin = new Thickness(0, 0, 7, 0);
        shortcut.VerticalAlignment = VerticalAlignment.Center;
        return Ui.Split(CompactView(), shortcut);
    }

    private UIElement FileShelfView()
    {
        var content = Ui.Stack();
        var heading = Ui.Stack(Ui.Text("Полка файлов", 17, true),
            Ui.Text(shelfFiles.Length == 0 ? "Перетащите сюда файлы или папки" : "Перетащите файл в нужное приложение", 12, quiet: true));
        var icon = Ui.Tile(FileGlyph, size: 36);
        icon.Margin = new Thickness(0, 0, 10, 0);
        DockPanel.SetDock(icon, Dock.Left);
        var introduction = new DockPanel { Children = { icon, heading } };
        var receive = Ui.Button("Принять с телефона · QR", () => Open(Page.Receive));
        Ui.Primary(receive);
        content.Children.Add(Ui.Card(Ui.Split(introduction, Ui.Row(Ui.Button("Снимок области", Screenshot, Glyph.Camera), receive))));
        if (shelfFiles.Length == 0) return content;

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
            var row = Ui.Stack(Ui.Split(file, new StackPanel { Orientation = Orientation.Horizontal, Children = { pin, remove } }));
            if (File.Exists(path)) row.Children.Add(FileActions(path));
            content.Children.Add(Ui.Card(row, true));
        }
        return content;
    }

    private Button FileDragButton(string label, string description, string[] paths, Action click)
    {
        var button = Ui.Button(label, click);
        button.Content = Ui.Text(label, 12, true);
        button.ToolTip = description;
        AutomationProperties.SetName(button, description);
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
        return button;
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
