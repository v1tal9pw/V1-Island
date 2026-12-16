namespace V1Island;

// The top edge stays open. The two concave curves meet the screen tangentially.
internal sealed class IslandSurface : Border
{
    private double left, right, radius, reveal;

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
        if (Child != null)
        {
            double r = Math.Max(0, radius - 1);
            Child.Clip = new RectangleGeometry(new Rect(0, -r, Math.Max(0, size.Width - left - right - 2),
                Math.Max(0, size.Height - 2) + r), r, r);
        }
        return result;
    }

    internal void SetReveal(double offset)
    {
        if (reveal == -offset) return;
        reveal = -offset;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        double bottom = ActualHeight - .5;
        double height = bottom - reveal;
        double x1 = left + .5, x2 = ActualWidth - right - .5;
        if (height <= 0 || x2 <= x1) return;
        double r = Math.Min(radius, Math.Min(height, x2 - x1) / 2);
        double depth = Math.Min(height - r, Math.Max(left, right) * .68);
        double fraction = Math.Min(1, height / 24);
        double l = left * fraction, p = right * fraction;
        var path = new StreamGeometry();
        using (var g = path.Open())
        {
            g.BeginFigure(new Point(x1 - l, reveal), true, false);
            g.BezierTo(new Point(x1 - l * .35, reveal), new Point(x1, reveal + depth * .23),
                new Point(x1, reveal + depth), true, false);
            g.LineTo(new Point(x1, bottom - r), true, false);
            g.QuadraticBezierTo(new Point(x1, bottom), new Point(x1 + r, bottom), true, false);
            g.LineTo(new Point(x2 - r, bottom), true, false);
            g.QuadraticBezierTo(new Point(x2, bottom), new Point(x2, bottom - r), true, false);
            g.LineTo(new Point(x2, reveal + depth), true, false);
            g.BezierTo(new Point(x2, reveal + depth * .23), new Point(x2 + p * .35, reveal),
                new Point(x2 + p, reveal), true, false);
        }
        path.Freeze();
        dc.DrawGeometry(Background, new Pen(BorderBrush, 1), path);
    }
}
