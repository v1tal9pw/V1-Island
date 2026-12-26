using System.Windows.Automation;
using System.Windows.Media.Animation;
using System.Windows.Shapes;

namespace V1Island;

internal static class Glyph
{
    internal const string Volume = "\uE767", Mic = "\uE720", Music = "\uE8D6", Play = "\uE768", Pause = "\uE769",
        Next = "\uE893", Previous = "\uE892", Headphones = "\uE7F6", Bluetooth = "\uE702", Timer = "\uE916",
        Camera = "\uE722", Battery = "\uE83F", Download = "\uE896", Keyboard = "\uE765", Network = "\uE701",
        Grid = "\uECA5", Settings = "\uE713", Close = "\uE711", Note = "\uE70B", Weather = "\uE753",
        Arrow = "\uE76C", Usb = "\uE88E", Monitor = "\uE7F4", Home = "\uE80F";
}

internal static class Ui
{
    internal static Brush Accent => (Brush)Application.Current.FindResource("Accent");
    internal static Brush AccentInk => (Brush)Application.Current.FindResource("AccentInk");
    internal static Brush Meter => (Brush)Application.Current.FindResource("Meter");
    internal static Brush Muted => (Brush)Application.Current.FindResource("MutedInk");
    internal static Brush Ink => (Brush)Application.Current.FindResource("Ink");
    internal static Brush Line => (Brush)Application.Current.FindResource("Line");
    internal static Brush Solid(byte a, byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromArgb(a, r, g, b));
        brush.Freeze();
        return brush;
    }

    internal static TextBlock Text(string text = "", double size = 13, bool bold = false, bool quiet = false)
    {
        var block = new TextBlock { Text = text, FontSize = size, FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal, VerticalAlignment = VerticalAlignment.Center };
        block.SetResourceReference(TextBlock.ForegroundProperty, quiet ? "MutedInk" : "Ink");
        return block;
    }

    internal static TextBlock Icon(string glyph, double size = 15, Brush? brush = null) =>
        new() { Text = glyph, FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = size, Foreground = brush ?? Ink,
            VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };

    internal static double MotionScale { get; set; }

    private sealed class MotionButton : Button
    {
        private readonly ScaleTransform press = new();

        internal MotionButton()
        {
            SetResourceReference(StyleProperty, typeof(Button));
            RenderTransformOrigin = new Point(.5, .5);
            RenderTransform = press;
        }

        protected override void OnIsPressedChanged(DependencyPropertyChangedEventArgs e)
        {
            base.OnIsPressedChanged(e);
            double speed = SystemParameters.ClientAreaAnimation ? MotionScale : 0;
            var time = TimeSpan.FromMilliseconds((IsPressed ? 85 : 185) * speed);
            double scale = IsPressed ? 1 - Math.Min(.055, 4 / Math.Max(1, ActualWidth)) : 1;
            var motion = time == TimeSpan.Zero ? null : new DoubleAnimation(scale, time)
                { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
            press.BeginAnimation(ScaleTransform.ScaleXProperty, motion);
            press.BeginAnimation(ScaleTransform.ScaleYProperty, motion);
        }
    }

    internal static Button Button(string label, Action click, string? glyph = null)
    {
        var button = new MotionButton { Content = glyph == null ? label : Icon(glyph), ToolTip = glyph == null ? null : label };
        if (glyph != null) button.Padding = new Thickness(8, 4, 8, 4);
        AutomationProperties.SetName(button, label);
        button.MouseEnter += (_, _) => Highlight(.7);
        button.MouseLeave += (_, _) => Highlight(0);
        void Highlight(double opacity)
        {
            if (button.Template?.FindName("Hover", button) is not Border hover) return;
            var duration = TimeSpan.FromMilliseconds(SystemParameters.ClientAreaAnimation ? (opacity > 0 ? 110 : 170) * MotionScale : 0);
            var start = hover.Opacity;
            hover.Opacity = opacity;
            hover.BeginAnimation(UIElement.OpacityProperty, duration == TimeSpan.Zero ? null :
                new DoubleAnimation(start, opacity, duration) { FillBehavior = FillBehavior.Stop, EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
        }
        button.Click += (_, _) => click();
        return button;
    }

    internal static Brush Contrast(Color c) =>
        .2126 * c.ScR + .7152 * c.ScG + .0722 * c.ScB > .179 ? Brushes.Black : Brushes.White;

    internal static bool WhiteTheme { get; private set; }
    internal static Brush Paint(string key) => (Brush)Application.Current.FindResource(key);
    internal static void ApplyTheme(bool white)
    {
        if (WhiteTheme == white) return;
        var source = new Uri(white ? "White.xaml" : "Black.xaml", UriKind.Relative);
        Application.Current.Resources.MergedDictionaries[0] = new ResourceDictionary { Source = source };
        WhiteTheme = white;
    }

    internal static void Primary(Button button)
    {
        button.SetResourceReference(Control.BackgroundProperty, "Accent");
        button.SetResourceReference(Control.ForegroundProperty, "OnAccent");
        if (button.Content is TextBlock icon) icon.SetResourceReference(TextBlock.ForegroundProperty,"OnAccent");
    }

    internal static StackPanel Stack(params UIElement[] children)
    {
        var stack = new StackPanel();
        foreach (var child in children) stack.Children.Add(child);
        return stack;
    }

    private sealed class ActionRow : WrapPanel
    {
        protected override void OnVisualChildrenChanged(DependencyObject added, DependencyObject removed)
        {
            base.OnVisualChildrenChanged(added, removed);
            if (added is FrameworkElement element && element.ReadLocalValue(MarginProperty) == DependencyProperty.UnsetValue)
                element.Margin = new Thickness(0, 0, 6, 5);
        }
    }

    internal static WrapPanel Row(params UIElement[] children)
    {
        var row = new ActionRow();
        foreach (var child in children) row.Children.Add(child);
        return row;
    }

    internal static Grid InputRow(UIElement field, Button action)
    {
        action.Margin = new Thickness(8, 0, 0, 0);
        return Split(field, action);
    }

    internal static Grid Split(UIElement left, UIElement right)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.Children.Add(left);
        grid.Children.Add(right);
        Grid.SetColumn(right, 1);
        return grid;
    }

    internal static Border Card(UIElement content, bool dense = false) => new()
    {
        Child = content, CornerRadius = new CornerRadius(15), Padding = new Thickness(dense ? 9 : 12),
        BorderBrush = Line, BorderThickness = new Thickness(1), Background = (Brush)Application.Current.FindResource("CardFill"),
        Margin = new Thickness(0, 0, 0, 7)
    };

    internal static Border Tile(string icon, Brush? accent = null, int size = 34) => new()
    {
        Width = size, Height = size, CornerRadius = new CornerRadius(size / 4d),
        Background = Paint("TileFill"), Child = Icon(icon, size / 2.2, accent ?? Accent),
        VerticalAlignment = VerticalAlignment.Center
    };

    internal static void Paginate(Panel list, int perPage)
    {
        int count = list.Children.Count;
        if (count <= perPage) return;
        int index = 0, pages = (count + perPage - 1) / perPage;
        var label = Text();
        Button previous = null!, next = null!;
        previous = Button("Предыдущая страница", () => Show(index - 1), Glyph.Previous);
        next = Button("Следующая страница", () => Show(index + 1), Glyph.Next);
        void Show(int page)
        {
            index = Math.Clamp(page, 0, pages - 1);
            for (int i = 0; i < count; i++)
                list.Children[i].Visibility = i / perPage == index ? Visibility.Visible : Visibility.Collapsed;
            label.Text = $"{index + 1} / {pages}";
            previous.IsEnabled = index > 0;
            next.IsEnabled = index + 1 < pages;
        }
        var controls = Row(previous, label, next);
        controls.HorizontalAlignment = HorizontalAlignment.Center;
        list.Children.Add(controls);
        Show(0);
    }

    internal static ScrollViewer Scroll(UIElement content) => new()
    {
        Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        PanningMode = PanningMode.VerticalOnly, Padding = new Thickness(0, 0, 2, 0)
    };

    internal static Slider Slider(string name, double maximum, double value, Action<double> change)
    {
        var slider = new Slider { Maximum = maximum, Value = value, SmallChange = maximum / 50, LargeChange = maximum / 10, IsMoveToPointEnabled = true };
        AutomationProperties.SetName(slider, name);
        slider.ValueChanged += (_, e) => { if (!ReferenceEquals(slider.Tag, Updating)) change(e.NewValue); };
        return slider;
    }

    private static readonly object Updating = new();
    internal static void Set(Slider slider, double value)
    {
        if (slider.IsMouseCaptureWithin) return;
        slider.Tag = Updating;
        slider.Value = value;
        slider.Tag = null;
    }

    internal static CheckBox Check(string label, bool value, Action<bool> toggle)
    {
        var caption = Text(label);
        caption.TextWrapping = TextWrapping.Wrap;
        caption.TextTrimming = TextTrimming.None;
        var check = new CheckBox { Content = caption, IsChecked = value, MinHeight = 26,
            Margin = new Thickness(0, 3, 0, 3), VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(check, label);
        check.Checked += (_, _) => toggle(true);
        check.Unchecked += (_, _) => toggle(false);
        return check;
    }

    internal static TextBox Entry(string hint, Action<string> submit, int limit = 500) =>
        TryEntry(hint, text => { submit(text); return true; }, limit);

    internal static TextBox TryEntry(string hint, Func<string, bool> submit, int limit)
    {
        var field = new TextBox { MaxLength = limit, ToolTip = hint, MinHeight = 36, VerticalContentAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(field, hint);
        field.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            e.Handled = true;
            if (field.Text.Trim() is { Length: > 0 } text) { if (submit(text)) field.Clear(); }
        };
        return field;
    }

    internal static Grid Hint(TextBox field, string hint)
    {
        var overlay = Text(hint, 12, quiet: true);
        overlay.IsHitTestVisible = false;
        overlay.Margin = new Thickness(11, 0, 8, 0);
        field.TextChanged += (_, _) => overlay.Visibility = field.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        return new Grid { Children = { field, overlay } };
    }

    internal static Button Menu(string label, IEnumerable<(string Label, Action Action)> choices, string? prefix = null, string? shortcutGroup = null)
    {
        var menu = new ContextMenu { Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        var button = Button(label + "  ▾", () => menu.IsOpen = true);
        button.Content = label;
        button.ContentTemplate = (DataTemplate)Application.Current.FindResource("PickerLabel");
        button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        menu.VerticalOffset = 4;
        menu.Opened += (_,_) =>
        {
            var selected = menu.Items.OfType<MenuItem>().FirstOrDefault(i => i.IsChecked);
            if (selected != null)
                menu.Dispatcher.InvokeAsync(() => { if (menu.IsOpen) selected.BringIntoView(); },DispatcherPriority.Loaded);
        };
        button.SizeChanged += (_, _) => menu.MinWidth = Math.Clamp(button.ActualWidth,184,menu.MaxWidth);
        button.Unloaded += (_, _) => menu.IsOpen = false;
        foreach (var (title, action) in choices)
        {
            var item = new MenuItem { Header = title };
            item.IsChecked = label == prefix + title;
            item.Click += (_, _) =>
            {
                action();
                if (prefix == null) return;
                button.Content = prefix + title;
                AutomationProperties.SetName(button, prefix + title);
                foreach (MenuItem choice in menu.Items) choice.IsChecked = choice == item;
            };
            menu.Items.Add(item);
        }
        menu.Tag = shortcutGroup ?? prefix?.TrimEnd(' ', '·') ?? "";
        menu.PreviewMouseRightButtonUp += (_, e) => IslandWindow.AssignMenuShortcut(button, menu, e);
        menu.PlacementTarget = button;
        button.ContextMenu = menu;
        return button;
    }

    internal static FrameworkElement Wave(Brush brush, bool motion)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        int[] heights = [8, 16, 11, 14];
        for (int i = 0; i < heights.Length; i++)
        {
            var bar = new Rectangle { Width = 2, Height = heights[i], RadiusX = 1, RadiusY = 1, Fill = brush, Margin = new Thickness(1.5, 0, 1.5, 0),
                RenderTransform = new ScaleTransform(1, .6), RenderTransformOrigin = new Point(.5, .5), VerticalAlignment = VerticalAlignment.Center };
            double duration = 225 + i * 87;
            if (motion)
                bar.Loaded += (_, _) => ((ScaleTransform)bar.RenderTransform).BeginAnimation(ScaleTransform.ScaleYProperty,
                    new DoubleAnimation(.3, 1, TimeSpan.FromMilliseconds(duration)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = new SineEase() });
            bar.Unloaded += (_, _) => ((ScaleTransform)bar.RenderTransform).BeginAnimation(ScaleTransform.ScaleYProperty, null);
            row.Children.Add(bar);
        }
        return row;
    }
}