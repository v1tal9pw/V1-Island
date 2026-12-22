using System.Diagnostics;
using System.Windows.Automation;
using System.Windows.Interop;
using System.Windows.Media.Imaging;

namespace V1Island;

internal sealed partial class IslandWindow
{
    private static FrameworkElement MixerLabel(AppSession app)
    {
        var slot = new Border
        {
            Width = 22, Height = 22, Margin = new Thickness(0, 0, 8, 0),
            Child = Ui.Icon(Glyph.Volume, 16, Ui.Muted)
        };
        DockPanel.SetDock(slot, Dock.Left);
        var title = Ui.Text(app.Name, 13, true);
        title.TextTrimming = TextTrimming.CharacterEllipsis;
        slot.Loaded += async (_, _) =>
        {
            var source = await Task.Run(() => ProcessIcon(app.Id));
            if (source == null || !slot.IsLoaded) return;
            var image = new Image { Source = source, Stretch = Stretch.Uniform };
            AutomationProperties.SetName(image, app.Name);
            slot.Child = image;
        };
        return new DockPanel { VerticalAlignment = VerticalAlignment.Center, Children = { slot, title } };
    }

    private static BitmapSource? ProcessIcon(uint id)
    {
        try
        {
            using var process = Process.GetProcessById((int)id);
            string? path = process.MainModule?.FileName;
            if (string.IsNullOrEmpty(path) || path.StartsWith(@"\\")) return null;
            using var icon = System.Drawing.Icon.ExtractAssociatedIcon(path);
            if (icon == null) return null;
            var bitmap = Imaging.CreateBitmapSourceFromHIcon(icon.Handle, Int32Rect.Empty,
                BitmapSizeOptions.FromEmptyOptions());
            bitmap.Freeze();
            return bitmap;
        }
        catch (Exception)
        {
            // A session can outlive its process or belong to a protected application.
            return null;
        }
    }
}
