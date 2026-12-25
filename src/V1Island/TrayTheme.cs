using Drawing = System.Drawing;
using Drawing2D = System.Drawing.Drawing2D;

namespace V1Island;

// NotifyIcon uses a WinForms menu. Resolve WPF brushes when painting so the palette stays in sync.
internal sealed class TrayTheme : Wf.ToolStripRenderer
{
    internal static Drawing.Color ColorFor(string key)
    {
        var c = ((SolidColorBrush)Application.Current.FindResource(key)).Color;
        return Drawing.Color.FromArgb(c.A,c.R,c.G,c.B);
    }

    protected override void OnRenderToolStripBackground(Wf.ToolStripRenderEventArgs e) =>
        e.Graphics.Clear(ColorFor("PopupFill"));

    protected override void OnRenderToolStripBorder(Wf.ToolStripRenderEventArgs e)
    {
        using var edge = new Drawing.Pen(ColorFor("Line"));
        e.Graphics.DrawRectangle(edge,0,0,e.ToolStrip.Width-1,e.ToolStrip.Height-1);
    }

    protected override void OnRenderMenuItemBackground(Wf.ToolStripItemRenderEventArgs e)
    {
        if (!e.Item.Selected || !e.Item.Enabled) return;
        float scale = e.Graphics.DpiX / 96f;
        float d = 14 * scale;
        float right = Math.Min(e.Item.Width,e.ToolStrip!.ClientSize.Width-e.Item.Bounds.Left) - 5 * scale - d, bottom = e.Item.Height - scale - d;
        if (right < 4 * scale || bottom < scale) return;
        using var path = new Drawing2D.GraphicsPath();
        path.AddArc(4*scale,scale,d,d,180,90);
        path.AddArc(right,scale,d,d,270,90);
        path.AddArc(right,bottom,d,d,0,90);
        path.AddArc(4*scale,bottom,d,d,90,90);
        path.CloseFigure();
        using var fill = new Drawing.SolidBrush(ColorFor("AccentFill"));
        var state = e.Graphics.Save();
        e.Graphics.SmoothingMode = Drawing2D.SmoothingMode.AntiAlias;
        e.Graphics.FillPath(fill,path);
        e.Graphics.Restore(state);
    }

    protected override void OnRenderItemText(Wf.ToolStripItemTextRenderEventArgs e)
    {
        var bounds = e.TextRectangle;
        bounds.Y = (e.Item.Height - bounds.Height)/2;
        e.TextRectangle = bounds;
        e.TextColor = ColorFor(e.Item.Enabled ? "Ink" : "MutedInk");
        base.OnRenderItemText(e);
    }
}
