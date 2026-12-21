using Drawing = System.Drawing;
using System.Drawing.Imaging;

namespace V1Island;

internal sealed partial class IslandWindow
{
    private bool capturing;

    internal async void Screenshot()
    {
        if (capturing || stopping) return;
        if (shelfFiles.Length >= ShelfCapacity)
        {
            Open(Page.Files);
            Feedback("Освободите место на полке перед снимком");
            return;
        }
        capturing = true;
        try
        {
            Dismiss();
            motion.Stop();
            Hide();
            layers.Children.Clear();
            await Task.Delay(150);
            if (stopping) return;
            var screens = Wf.Screen.AllScreens.Select(s => s.Bounds).Distinct().ToArray();
            var bounds = screens.Aggregate(Drawing.Rectangle.Union);
            using var image = new Drawing.Bitmap(bounds.Width, bounds.Height, System.Drawing.Imaging.PixelFormat.Format32bppRgb);
            RegionCapture.Freeze(image, bounds, screens);
            using var picker = new RegionCapture(bounds, image, screens);
            if (picker.ShowDialog() != Wf.DialogResult.OK || stopping) return;
            var rect = picker.Selection;
            var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "V1 Island");
            string path = await Task.Run(() => RegionCapture.Save(image, rect, folder));
            if (stopping) return;
            shelfFiles = [path, .. shelfFiles];
            store.Write("file-shelf", shelfFiles);
            Open(Page.Files);
            Feedback($"Снимок {rect.Width} × {rect.Height} · Изображения → V1 Island");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or
            InvalidOperationException or System.Runtime.InteropServices.ExternalException or OutOfMemoryException)
        {
            if (!stopping) { Open(Page.Files); Feedback("Не удалось сделать снимок или сохранить PNG"); }
        }
        finally { capturing = false; }
    }
}

// Use physical pixels for both the frozen screen and the selection rectangle.
internal sealed class RegionCapture : Wf.Form
{
    private readonly Drawing.Bitmap image;
    private readonly Drawing.Rectangle[] monitors;
    private Drawing.Point? anchor;
    internal Drawing.Rectangle Selection { get; private set; }

    internal static void Freeze(Drawing.Bitmap image, Drawing.Rectangle desktop, Drawing.Rectangle[] screens)
    {
        using var graphics = Drawing.Graphics.FromImage(image);
        graphics.Clear(Drawing.Color.Black);
        foreach (var screen in screens)
            graphics.CopyFromScreen(screen.Location, new Drawing.Point(screen.X - desktop.X, screen.Y - desktop.Y), screen.Size);
    }

    internal RegionCapture(Drawing.Rectangle screen, Drawing.Bitmap bitmap, Drawing.Rectangle[] screens)
    {
        image = bitmap;
        monitors = screens.Select(s => new Drawing.Rectangle(s.X - screen.X, s.Y - screen.Y, s.Width, s.Height)).ToArray();
        FormBorderStyle = Wf.FormBorderStyle.None;
        StartPosition = Wf.FormStartPosition.Manual;
        AutoScaleMode = Wf.AutoScaleMode.None;
        Bounds = screen;
        DoubleBuffered = true;
        ShowInTaskbar = false;
        TopMost = true;
        // Windows may constrain the initial window to the monitor where it was created.
        Load += (_, _) => Native.SetWindowPos(Handle, new nint(-1), screen.X, screen.Y, screen.Width, screen.Height, 0x0010);
        Cursor = Wf.Cursors.Cross;
        KeyPreview = true;
        KeyDown += (_, e) => { if (e.KeyCode == Wf.Keys.Escape) DialogResult = Wf.DialogResult.Cancel; };
        Deactivate += (_, _) => { if (DialogResult == Wf.DialogResult.None) DialogResult = Wf.DialogResult.Cancel; };
        MouseDown += (_, e) =>
        {
            if (e.Button == Wf.MouseButtons.Right) { DialogResult = Wf.DialogResult.Cancel; return; }
            if (e.Button != Wf.MouseButtons.Left) return;
            anchor = e.Location;
            Capture = true;
            Selection = Drawing.Rectangle.Empty;
            Invalidate();
        };
        MouseMove += (_, e) =>
        {
            if (anchor is not { } start) return;
            Selection = RegionBetween(start, e.Location, image.Size);
            Invalidate();
        };
        MouseUp += (_, e) =>
        {
            if (anchor is not { } start || e.Button != Wf.MouseButtons.Left) return;
            Selection = RegionBetween(start, e.Location, image.Size);
            Capture = false;
            anchor = null;
            if (Selection.Width > 1 && Selection.Height > 1) DialogResult = Wf.DialogResult.OK;
            else Invalidate();
        };
    }

    internal static Drawing.Rectangle RegionBetween(Drawing.Point a, Drawing.Point b, Drawing.Size size) =>
        Drawing.Rectangle.Intersect(new Drawing.Rectangle(Drawing.Point.Empty, size),
            Drawing.Rectangle.FromLTRB(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Max(a.X, b.X), Math.Max(a.Y, b.Y)));

    protected override void OnPaint(Wf.PaintEventArgs e)
    {
        var g = e.Graphics;
        g.DrawImageUnscaled(image, 0, 0);
        using var shade = new Drawing.SolidBrush(Drawing.Color.FromArgb(110, 4, 10, 20));
        g.FillRectangle(shade, ClientRectangle);
        if (Selection.Width > 0 && Selection.Height > 0)
        {
            g.DrawImage(image, Selection, Selection, Drawing.GraphicsUnit.Pixel);
            g.DrawRectangle(Drawing.Pens.DeepSkyBlue, Selection);
        }
        string label = anchor == null ? "Выделите область   ·   Esc — отмена" : $"{Selection.Width} × {Selection.Height}";
        using var font = new Drawing.Font("Segoe UI", 11, Drawing.FontStyle.Bold);
        var text = Wf.TextRenderer.MeasureText(label, font);
        foreach (var monitor in monitors)
        {
            var box = new Drawing.Rectangle(monitor.X + (monitor.Width - text.Width) / 2 - 12,
                monitor.Y + 24, text.Width + 24, text.Height + 16);
            g.FillRectangle(Drawing.Brushes.Black, box);
            Wf.TextRenderer.DrawText(g, label, font, box, Drawing.Color.White,
                Wf.TextFormatFlags.HorizontalCenter | Wf.TextFormatFlags.VerticalCenter);
        }
    }

    internal static string Save(Drawing.Bitmap image, Drawing.Rectangle area, string folder)
    {
        Directory.CreateDirectory(folder);
        string path = Path.Combine(folder, $"Снимок {DateTime.Now:yyyy-MM-dd HH-mm-ss-fff}.png");
        using var crop = image.Clone(area, System.Drawing.Imaging.PixelFormat.Format32bppRgb);
        using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
        crop.Save(file, ImageFormat.Png);
        return path;
    }
}
