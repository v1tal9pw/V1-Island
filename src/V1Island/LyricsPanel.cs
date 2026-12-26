using System.Globalization;
using System.Windows.Documents;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;

namespace V1Island;

internal sealed class LyricsPanel : Grid
{
    private readonly double motion;
    private readonly TextBlock message = Ui.Text("", 16, true);
    private readonly Canvas stage = new() { ClipToBounds = true, Background = Brushes.Transparent };
    private readonly StackPanel rows = Ui.Stack();
    private readonly TranslateTransform shift = new();
    private (double Time, string Text)[] song = [];
    private int index = -2;
    private double position, duration;
    private Color? accent;
    private TextBlock? bright;
    private Run? run;
    private int[] letters = [];

    internal LyricsPanel(double motion)
    {
        this.motion = motion;
        MinHeight = 140;
        Margin = new Thickness(2, 4, 2, 0);
        message.TextWrapping = TextWrapping.Wrap;
        message.TextAlignment = TextAlignment.Center;
        var fade = new LinearGradientBrush(new GradientStopCollection
        {
            new(Colors.Transparent, 0), new(Colors.Black, .26),
            new(Colors.Black, .70), new(Colors.Transparent, 1)
        }, 90) { MappingMode = BrushMappingMode.Absolute, StartPoint = new Point(0,0) };
        stage.OpacityMask = fade;
        rows.RenderTransform = shift;
        stage.Children.Add(rows);
        Children.Add(stage);
        Children.Add(message);
        SizeChanged += (_, _) =>
        {
            fade.EndPoint = new Point(0, ActualHeight);
            if (song.Length > 0) Layout(false);
        };
    }

    internal void Message(string text)
    {
        if (song.Length != 0)
        {
            song = [];
            rows.Children.Clear();
            bright = null;
            run = null;
            Background = null;
            index = -2;
        }
        message.Text = text;
        message.Visibility = Visibility.Visible;
    }

    internal void Show((double Time, string Text)[] data, double seconds, double length, Color? color)
    {
        if (data.Length == 0) { Message("Синхронный текст не найден"); return; }
        bool changed = data != song;
        message.Visibility = Visibility.Collapsed;
        song = data;
        position = seconds;
        duration = length;
        if (changed || accent != color)
        {
            accent = color;
            var tint = color ?? (Ui.WhiteTheme ? Colors.SlateGray : Colors.RosyBrown);
            Background = new RadialGradientBrush(Color.FromArgb(44,tint.R,tint.G,tint.B),
                Color.FromArgb(0,tint.R,tint.G,tint.B)) { RadiusX = .5, RadiusY = .5 };
        }
        int lo = 0, hi = data.Length;
        while (lo < hi)
        {
            int mid = (lo + hi) / 2;
            if (data[mid].Time <= seconds) lo = mid + 1;
            else hi = mid;
        }
        int next = lo - 1;
        if (changed || next != index)
        {
            bool slide = !changed && next == index + 1;
            index = next;
            Layout(slide);
        }
        else Highlight();
    }

    private void Layout(bool slide)
    {
        if (ActualWidth < 30 || ActualHeight < 10) return;
        rows.Children.Clear();
        run = null;
        bright = null;
        double width = ActualWidth - 16;
        rows.Width = width;
        Canvas.SetLeft(rows, 8);
        double font = Math.Clamp(width / 18, 17, 25);
        double y = 0, center = 0, previous = 0;
        int focus = Math.Max(0,index);
        for (int i = Math.Max(0,focus-9); i <= Math.Min(song.Length-1,focus+9); i++)
        {
            int distance = i - index;
            string text = string.IsNullOrWhiteSpace(song[i].Text) ? "♪" : song[i].Text;
            TextBlock Line() => new()
            {
                FontFamily = new FontFamily("Segoe UI Variable Display, Segoe UI"),
                FontWeight = FontWeights.Bold, FontSize = font, Foreground = Ui.Ink,
                TextWrapping = TextWrapping.Wrap, LineHeight = font * 1.22
            };
            var dim = Line();
            dim.Text = text;
            dim.Opacity = distance switch { -1 => .82, 0 => .36, 1 or -2 => .5, _ => .34 };
            var cell = new Grid { Children = { dim }, Margin = new Thickness(0, font*.34, 0, font*.34) };
            if (distance == 0)
            {
                bright = Line();
                run = new Run(text);
                bright.Inlines.Add(run);
                letters = StringInfo.ParseCombiningCharacters(text);
                bright.Effect = new DropShadowEffect { ShadowDepth = 0, BlurRadius = 11,
                    Color = Ui.WhiteTheme ? Colors.Black : Colors.White, Opacity = Ui.WhiteTheme ? .15 : .45 };
                cell.Children.Add(bright);
            }
            rows.Children.Add(cell);
            cell.Measure(new Size(width, double.PositiveInfinity));
            double height = cell.DesiredSize.Height;
            if (i == focus) center = y + height / 2;
            if (i == focus-1) previous = y + height / 2;
            y += height;
        }
        Canvas.SetTop(rows, ActualHeight*.5 - center);
        rows.Measure(new Size(width,double.PositiveInfinity));
        rows.Arrange(new Rect(0,0,width,rows.DesiredSize.Height));
        shift.BeginAnimation(TranslateTransform.YProperty, slide && motion > 0 && index > 0
            ? new DoubleAnimation(center-previous, 0, TimeSpan.FromMilliseconds(350*motion))
                { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }, FillBehavior = FillBehavior.Stop }
            : null);
        Highlight();
    }

    // LRC provides line timestamps. Interpolate graphemes, respecting wrapped lines.
    private void Highlight()
    {
        if (bright == null || run == null || letters.Length == 0) return;
        double start = song[index].Time;
        double end = index+1 < song.Length ? song[index+1].Time : duration;
        double progress = motion <= 0 || end <= start ? 1 : Math.Clamp((position-start)/(end-start), 0, 1);
        double cursor = progress * (letters.Length-1);
        int n = (int)cursor;
        var pointer = run.ContentStart.GetPositionAtOffset(letters[n]);
        if (progress >= 1 || pointer == null || !pointer.HasValidLayout) { bright.Clip = null; return; }
        var rect = pointer.GetCharacterRect(LogicalDirection.Forward);
        if (rect.IsEmpty) { bright.Clip = null; return; }
        double x = rect.Left + bright.FontSize * .55;
        if (n+1 < letters.Length && run.ContentStart.GetPositionAtOffset(letters[n+1]) is { } next)
        {
            var right = next.GetCharacterRect(LogicalDirection.Forward);
            if (right.Top == rect.Top) x = rect.Left + (right.Left-rect.Left) * (cursor-n);
        }
        var clip = new GeometryGroup { FillRule = FillRule.Nonzero };
        clip.Children.Add(new RectangleGeometry(new Rect(0,0,bright.ActualWidth,Math.Max(0,rect.Top))));
        clip.Children.Add(new RectangleGeometry(new Rect(0,rect.Top,Math.Max(x,bright.FontSize*.6),rect.Height)));
        bright.Clip = clip;
    }
}
