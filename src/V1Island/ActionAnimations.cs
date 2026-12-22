using System.Windows.Media.Animation;
using System.Windows.Shapes;

namespace V1Island;

internal sealed partial class IslandWindow
{
    private long previousUntil;
    private double TrackOffset => Environment.TickCount64 < previousUntil ? -14 : 14;
    private (string Title, string Artist)? displayedTrack;
    private bool displayedPlaying;

    private DoubleAnimation Ease(double from, double to, double ms) =>
        new(from, to, TimeSpan.FromMilliseconds(ms * MotionScale))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            FillBehavior = FillBehavior.Stop
        };

    private void SlideIn(FrameworkElement element, double offset)
    {
        if (MotionScale <= 0) return;
        var shift = new TranslateTransform();
        element.RenderTransform = shift;
        shift.BeginAnimation(TranslateTransform.XProperty, Ease(offset, 0, 260));
        element.BeginAnimation(OpacityProperty, Ease(.2, 1, 200));
    }

    private void Pulse(FrameworkElement element)
    {
        if (MotionScale <= 0) return;
        var scale = new ScaleTransform();
        element.RenderTransformOrigin = new Point(.5, .5);
        element.RenderTransform = scale;
        var pulse = Ease(.78, 1, 300);
        pulse.EasingFunction = new BackEase { Amplitude = 1.6, EasingMode = EasingMode.EaseOut };
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, pulse);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, pulse);
    }

    private static Grid MicMark(FrameworkElement icon, out Line slash)
    {
        slash = new Line
        {
            X1 = 1, Y1 = 1, X2 = 17, Y2 = 17, Stroke = Brushes.White, StrokeThickness = 2,
            StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round
        };
        return new Grid { Width = 18, Height = 18, Children = { icon, slash } };
    }

    private void SetMicMark(Grid mark, Line slash, bool muted, bool animate)
    {
        double end = muted ? 17 : 1;
        slash.X2 = slash.Y2 = end;
        slash.Opacity = muted ? 1 : 0;
        if (!animate || MotionScale <= 0) return;
        Pulse(mark);
        var draw = Ease(muted ? 1 : 17, end, 270);
        slash.BeginAnimation(Line.X2Property, draw);
        slash.BeginAnimation(Line.Y2Property, draw);
        slash.BeginAnimation(OpacityProperty, Ease(muted ? 0 : 1, slash.Opacity, muted ? 90 : 270));
    }

    private void AnimatePlayerChange(Track track, Border cover, FrameworkElement caption, FrameworkElement? toggle)
    {
        var key = (track.Title, track.Artist);
        if (displayedTrack != key)
        {
            SlideIn(caption, TrackOffset);
            AnimateCover(cover, 260 * MotionScale);
        }
        else if (displayedPlaying != track.Playing)
            Pulse(toggle ?? cover);
        displayedTrack = key;
        displayedPlaying = track.Playing;
    }
}
