namespace V1Island;

// The top edge stays open. The two concave curves meet the screen tangentially.
internal sealed class IslandSurface : Border
{
    private double left, right, radius, visible = 1;

    private double cropLeft, cropRight, cropBottom;

    internal void SetViewport(double start, double end, double bottom, double corner)
    {
        if ((cropLeft, cropRight, cropBottom, radius) == (start, end, bottom, corner)) return;
        (cropLeft, cropRight, cropBottom, radius) = (start, end, bottom, corner);
        UpdateClip(RenderSize);
        InvalidateVisual();
    }

    internal void SetShape(double leftWing, double rightWing, double bottomRadius)
    {
        if ((left, right, radius) == (leftWing, rightWing, bottomRadius)) return;
        (left, right, radius) = (leftWing, rightWing, bottomRadius);
        Padding = new Thickness(left + 1, 1, right + 1, 1);
        InvalidateArrange();
        InvalidateVisual();
    }

    protected override Size ArrangeOverride(Size size)
    {
        var result = base.ArrangeOverride(size);
        UpdateClip(size);
        return result;
    }

    // Expand the outline around its centre without scaling text or moving the HWND.
    private double Inset(double width) =>
        Math.Max(0, width - left - right - cropLeft - cropRight - 32) * .5 * Math.Pow(1 - visible, 1.65);

    private void UpdateClip(Size size)
    {
        if (Child == null) return;
        double inset = Inset(size.Width);
        double width = Math.Max(0, size.Width - left - right - cropLeft - cropRight - 2 - 2 * inset);
        double height = Math.Max(0, (size.Height - cropBottom) * visible - 2);
        double r = Math.Min(Math.Max(0, radius - 1), Math.Min(width, height) / 2);
        Child.Clip = new RectangleGeometry(new Rect(cropLeft + inset, -r, width, height + r), r, r);
        double fade = Math.Clamp((visible - .30) / .64, 0, 1);
        Child.Opacity = fade * fade * (3 - 2 * fade);
    }

    internal void SetReveal(double fraction)
    {
        if (visible == fraction) return;
        visible = fraction;
        Opacity = Math.Min(1, fraction * 5);
        UpdateClip(RenderSize);
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        double bottom = (ActualHeight - cropBottom) * visible - .5;
        double inset = Inset(ActualWidth);
        double x1 = left + cropLeft + .5 + inset, x2 = ActualWidth - right - cropRight - .5 - inset;
        if (bottom <= 0 || x2 <= x1) return;
        double r = Math.Min(radius, Math.Min(bottom, x2 - x1) / 2);
        double depth = Math.Min(bottom - r, Math.Max(left, right) * .68);
        double fraction = Math.Min(1, bottom / 24);
        double l = left * fraction, p = right * fraction;
        var path = new StreamGeometry();
        using (var g = path.Open())
        {
            g.BeginFigure(new Point(x1 - l, 0), true, false);
            g.BezierTo(new Point(x1 - l * .35, 0), new Point(x1, depth * .23),
                new Point(x1, depth), true, false);
            g.LineTo(new Point(x1, bottom - r), true, false);
            g.BezierTo(new Point(x1, bottom - r * .34), new Point(x1 + r * .34, bottom), new Point(x1 + r, bottom), true, false);
            g.LineTo(new Point(x2 - r, bottom), true, false);
            g.BezierTo(new Point(x2 - r * .34, bottom), new Point(x2, bottom - r * .34), new Point(x2, bottom - r), true, false);
            g.LineTo(new Point(x2, depth), true, false);
            g.BezierTo(new Point(x2, depth * .23), new Point(x2 + p * .35, 0),
                new Point(x2 + p, 0), true, false);
        }
        path.Freeze();
        dc.DrawGeometry(Background, new Pen(BorderBrush, 1), path);
    }
}
