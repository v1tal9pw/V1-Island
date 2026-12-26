using System.Windows.Automation;
using System.Windows.Media.Imaging;

namespace V1Island;

internal sealed partial class IslandWindow
{
    private static readonly SemaphoreSlim PreviewSlots = new(2);

    private FrameworkElement WithShelfPreview(string path, StackPanel row)
    {
        string name = Path.GetFileName(path);
        bool expanded = false;
        BitmapSource? small = null;
        var image = new Image { Stretch = Stretch.Uniform };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
        AutomationProperties.SetName(image, "Миниатюра файла");
        var button = Ui.Button("Увеличить: " + name, () => { });
        button.Padding = new Thickness(2);
        button.Background = Ui.Solid(105, 5, 11, 21);
        button.Content = Ui.Icon(Glyph.Camera, 18, Ui.Muted);
        EnableFileDrag(button, [path]);
        var panel = new DockPanel { Children = { button, row } };

        void SetSize(bool large)
        {
            expanded = large;
            DockPanel.SetDock(button, large || shelfFiles.Length > 1 ? Dock.Top : Dock.Left);
            button.Width = large ? double.NaN : 88;
            button.Height = large ? 198 : 62;
            button.Margin = large ? new Thickness(0, 0, 0, 8) : new Thickness(0, 0, 10, 0);
            string hint = (large ? "Свернуть: " : "Увеличить: ") + name;
            button.ToolTip = hint;
            AutomationProperties.SetName(button, hint);
        }

        SetSize(false);
        button.Loaded += async (_, _) =>
        {
            if (small != null) return;
            await PreviewSlots.WaitAsync();
            try
            {
                if (!button.IsLoaded) return;
                small = await Task.Run(() => ReadShelfPreview(path, 176, 124));
                image.Source = small;
                button.Content = image;
            }
            catch (Exception)
            {
                button.ToolTip = "Предпросмотр недоступен";
                button.Content = Ui.Icon(FileGlyph, 18, Ui.Muted);
            }
            finally { PreviewSlots.Release(); }
        };
        button.Click += async (_, _) =>
        {
            if (small == null) return;
            SetSize(!expanded);
            image.Source = small;
            _ = panel.Dispatcher.BeginInvoke(() => panel.BringIntoView(), DispatcherPriority.Loaded);
            if (!expanded) return;
            try
            {
                var large = await Task.Run(() => ReadShelfPreview(path, 1100, 396));
                if (expanded && button.IsLoaded) image.Source = large;
            }
            catch (Exception)
            {
                if (expanded && button.IsLoaded) Feedback("Не удалось загрузить увеличенное изображение");
            }
        };
        return panel;
    }

    private static BitmapSource ReadShelfPreview(string path, int width, int height)
    {
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var frame = BitmapFrame.Create(file, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
        int w = frame.PixelWidth, h = frame.PixelHeight;
        if ((long)w * h > 50_000_000) throw new InvalidDataException();
        file.Position = 0;
        var bitmap = new BitmapImage();
        bitmap.BeginInit();
        bitmap.CacheOption = BitmapCacheOption.OnLoad;
        bitmap.StreamSource = file;
        if (w > width || h > height)
        {
            if ((long)w * height >= (long)h * width) bitmap.DecodePixelWidth = width;
            else bitmap.DecodePixelHeight = height;
        }
        bitmap.EndInit();
        bitmap.Freeze();
        return bitmap;
    }
}
