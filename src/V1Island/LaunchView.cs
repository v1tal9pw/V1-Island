using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Interop;

namespace V1Island;

internal sealed partial class IslandWindow
{
    private Action? updateLevel;
    private FrameworkElement LaunchView()
    {
        var top = new DockPanel { Height = 174 };
        if (prefs.ShowLevel)
        {
            var display = Level(true);
            DockPanel.SetDock(display,Dock.Right);
            top.Children.Add(display);
            var volume = Level();
            DockPanel.SetDock(volume,Dock.Right);
            top.Children.Add(volume);
        }
        if (prefs.ShowGraph)
        {
            var graph = LoadGraph();
            DockPanel.SetDock(graph,Dock.Right);
            top.Children.Add(graph);
        }
        mediaHost = new Border { Child = MediaContents(true), Padding = new Thickness(12,7,16,5) };
        TintPlayer();
        top.Children.Add(mediaHost);
        var layout = Ui.Stack();
        if (prefs.FixedPanel)
        {
            clockDisplay = Ui.Text("", 34, true);
            clockDate = Ui.Text("", 13, quiet:true);
            System.Windows.Documents.Typography.SetNumeralAlignment(clockDisplay,FontNumeralAlignment.Tabular);
            var header = Ui.Split(clockDisplay,clockDate).WithMargin(new Thickness(12,0,16,10));
            top.VerticalAlignment = VerticalAlignment.Center;
            var overview = Ui.Card(top, true);
            return PageBody(header, overview, prefs.ShowDock ? LaunchDock() : null);
        }
        layout.Children.Add(top);
        if (prefs.ShowDock) layout.Children.Add(LaunchDock());
        return layout;
    }

    private void TintPlayer()
    {
        if (mediaHost == null || page != Page.Home || prefs.ClassicHome) return;
        mediaHost.CornerRadius = new CornerRadius(19);
        mediaHost.Background = media.Current?.Accent is Color c ? new RadialGradientBrush(
            Color.FromArgb(53,c.R,c.G,c.B),Color.FromArgb(0,c.R,c.G,c.B))
            { Center = new Point(.12,.18), GradientOrigin = new Point(.12,.18), RadiusX = .84, RadiusY = 1 } : null;
    }

    private FrameworkElement LoadGraph()
    {
        bool memory = store.Read<bool>("home-memory");
        var value = Ui.Text("—",31,true);
        System.Windows.Documents.Typography.SetNumeralAlignment(value,FontNumeralAlignment.Tabular);
        var delta = Ui.Text("",11,quiet:true);
        var trace = new System.Windows.Shapes.Polyline { Stroke = Ui.Meter, StrokeThickness = 2,
            StrokeLineJoin = PenLineJoin.Round, Height = 54, Width = 172 };
        var points = new Queue<double>();
        var choose = Ui.Button(memory ? "Память  ›" : "Процессор  ›", () =>
        {
            memory = !memory;
            store.Write("home-memory",memory);
            Open(Page.Home);
        });
        choose.HorizontalAlignment = HorizontalAlignment.Left;
        choose.Background = Brushes.Transparent;
        var panel = Ui.Stack(choose,Ui.Split(value,delta),trace.WithMargin(new Thickness(0,12,0,0)));
        panel.Width = 172;
        panel.Margin = new Thickness(18,9,24,0);
        ulong idle = 0, total = 0;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        void Sample()
        {
            double sample;
            if (memory)
            {
                var m = new Native.MemoryStatus { Size = (uint)Marshal.SizeOf<Native.MemoryStatus>() };
                if (!Native.GlobalMemoryStatusEx(ref m)) return;
                sample = m.Load;
            }
            else
            {
                if (!Native.GetSystemTimes(out var rest,out var kernel,out var user)) return;
                ulong ticks = kernel.Value + user.Value;
                var (last,old) = (total,idle);
                (total,idle) = (ticks,rest.Value);
                if (last == 0 || last >= ticks || idle < old) return;
                sample = Math.Clamp(100 * (1 - (idle-old)/(double)(total-last)),0,100);
            }
            if (points.Count > 0) delta.Text = $"{sample-points.Last():+0.0;-0.0;0} п.п.";
            if (points.Count == 24) points.Dequeue();
            points.Enqueue(sample);
            value.Text = $"{sample:F0}%";
            trace.Points = new PointCollection(points.Select((v,i) => new Point(1+i*170d/Math.Max(1,points.Count-1),52-v*.50)));
        }
        panel.Loaded += (_,_) => { Sample(); timer.Start(); };
        panel.Unloaded += (_,_) => timer.Stop();
        timer.Tick += (_,_) => Sample();
        return panel;
    }

    private FrameworkElement Level(bool brightness = false)
    {
        var percent = Ui.Text("",12,true);
        percent.HorizontalAlignment = HorizontalAlignment.Center;
        var fill = new Border { Background = Ui.Meter, VerticalAlignment = VerticalAlignment.Bottom };
        var track = new Grid { Background = Ui.Paint("TrackFill"), Width = 42, Height = 116,
            Cursor = Cursors.Hand, Clip = new RectangleGeometry(new Rect(0,0,42,116),21,21), Children = { fill } };
        double current = 0, restore = 75;
        var bounds = Display.Bounds;
        nint display = Native.MonitorFromPoint(new() { X=bounds.Left+1,Y=bounds.Top+1 },0);
        var write = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(130) };
        Button mute = null!;
        mute = Ui.Button(brightness ? "Приглушить / восстановить яркость" : "Звук вкл / выкл",() =>
        {
            if (!brightness) { audio.ToggleMute(false); return; }
            if (current > 15) { restore = current; Set(15); } else Set(restore);
        },brightness ? "\uE706" : Glyph.Volume);
        mute.Background = mute.BorderBrush = Brushes.Transparent;
        mute.VerticalAlignment = VerticalAlignment.Bottom;
        mute.Margin = new Thickness(0,0,0,5);
        track.Children.Add(mute);
        void Paint(double level)
        {
            current = level;
            ((TextBlock)mute.Content).Foreground = level > 17 && fill.Background is SolidColorBrush paint
                ? Ui.Contrast(paint.Color) : Ui.Ink;
            double next = 1.16 * level;
            if (fill.Height != next)
            {
                double old = fill.ActualHeight;
                fill.Height = next;
                fill.BeginAnimation(HeightProperty,MotionScale == 0 || track.IsMouseCaptured ? null :
                    new DoubleAnimation(old,next,TimeSpan.FromMilliseconds(105 * MotionScale)) { FillBehavior = FillBehavior.Stop });
            }
            percent.Text = brightness || audio.Available ? $"{level:F0}%" : "—";
            track.IsEnabled = brightness || audio.Available;
            if (!brightness) ((TextBlock)mute.Content).Text = audio.Muted ? "\uE74F" : Glyph.Volume;
        }
        void Set(double level)
        {
            level = Math.Clamp(level,0,100);
            if (brightness) { write.Stop(); write.Start(); }
            else audio.SetVolume(level);
            Paint(level);
        }
        var panel = Ui.Stack(percent, track.WithMargin(new Thickness(0,7,0,0))).WithMargin(new Thickness(4,13,16,0));
        if (brightness)
        {
            panel.Width = 0;
            panel.Margin = new Thickness();
            panel.Loaded += async (_,_) =>
            {
                if (await DisplayLevel.Access(display) is not double initial || !panel.IsLoaded) return;
                panel.Width = 42;
                panel.Margin = new Thickness(0,13,6,0);
                Paint(initial);
            };
            write.Tick += async (_,_) =>
            {
                write.Stop();
                if (await DisplayLevel.Access(display,current) == null && panel.IsLoaded) Feedback("Монитор не принял изменение яркости");
            };
        }
        else
        {
            updateLevel = () => { if (!track.IsMouseCaptured) Paint(audio.Volume); };
            updateLevel();
        }
        track.MouseLeftButtonDown += (_,e) => { track.CaptureMouse(); Set(100-e.GetPosition(track).Y/1.16); };
        track.MouseMove += (_,e) => { if (track.IsMouseCaptured) Set(100-e.GetPosition(track).Y/1.16); };
        track.MouseLeftButtonUp += (_,_) => track.ReleaseMouseCapture();
        track.MouseWheel += (_,e) => { Set(current + Math.Sign(e.Delta)*2); e.Handled = true; };
        return panel;
    }

    private static readonly Dictionary<string,BitmapSource> icons = new(StringComparer.OrdinalIgnoreCase);
    private FrameworkElement LaunchDock()
    {
        var items = Favorites();
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
        foreach (var item in items.Take(10))
        {
            var b = Ui.Button(item.Name,() => LaunchFavorite(item),item.Website ? Glyph.Network : "\uE8B7");
            var menu = new ContextMenu();
            var remove = new MenuItem { Header = "Убрать из избранного" };
            remove.Click += (_,_) => { items.Remove(item); SaveFavorites(items); };
            menu.Items.Add(remove);
            b.ContextMenu = menu;
            b.MouseRightButtonUp += (_,e) => { e.Handled = true; menu.PlacementTarget = b; menu.IsOpen = true; };
            if (!item.Website && !item.Target.StartsWith(@"\\"))
                b.Loaded += async (_,_) =>
                {
                    if (!icons.TryGetValue(item.Target,out var bitmap))
                    {
                        bitmap = await Task.Run(() =>
                        {
                            try
                            {
                                using var icon = System.Drawing.Icon.ExtractAssociatedIcon(item.Target);
                                if (icon == null) return null;
                                var source = Imaging.CreateBitmapSourceFromHIcon(icon.Handle,Int32Rect.Empty,BitmapSizeOptions.FromEmptyOptions());
                                source.Freeze();
                                return source;
                            }
                            catch (Exception) { return null; }
                        });
                        if (bitmap == null) return;
                        if (icons.Count >= 64) icons.Clear();
                        icons[item.Target] = bitmap;
                    }
                    if (b.IsLoaded) b.Content = new Image { Width = 28, Height = 28, Source = bitmap };
                };
            if (!item.Website && Path.GetExtension(item.Target).Equals(".exe",StringComparison.OrdinalIgnoreCase))
            {
                b.Loaded += async (_,_) =>
                {
                    bool running = await Task.Run(() =>
                    {
                        bool found = false;
                        foreach (var process in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(item.Target)))
                        {
                            using (process)
                            {
                                try { found |= string.Equals(process.MainModule?.FileName,item.Target,StringComparison.OrdinalIgnoreCase); }
                                catch (Exception) { /* Access to protected processes is optional. */ }
                            }
                        }
                        return found;
                    });
                    if (running && b.IsLoaded)
                    {
                        b.BorderBrush = Ui.Meter;
                        b.BorderThickness = new Thickness(0,0,0,2);
                    }
                };
            }
            Point start = default;
            b.PreviewMouseLeftButtonDown += (_,e) => start = e.GetPosition(row);
            b.PreviewMouseMove += (_,e) =>
            {
                if (b.IsMouseCaptured && e.LeftButton == MouseButtonState.Pressed && (e.GetPosition(row)-start).Length > 6)
                {
                    b.ReleaseMouseCapture();
                    DragDrop.DoDragDrop(b,new DataObject("V1.Dock",item.Id.ToString()),DragDropEffects.Move);
                }
            };
            b.AllowDrop = true;
            b.Drop += (_,e) =>
            {
                if (e.Data.GetData("V1.Dock") is not string id) return;
                var source = items.Find(f => f.Id.ToString() == id);
                if (source == null || source == item) return;
                int index = items.IndexOf(item);
                items.Remove(source);
                items.Insert(index,source);
                SaveFavorites(items);
            };
            row.Children.Add(b);
        }
        if (items.Count == 0)
            row.Children.Add(Ui.Button("Добавить приложение",() => PickFavorite(false)));
        else row.Children.Add(Ui.Button("Добавить приложение",() => PickFavorite(false),"\uE710"));
        row.Children.Add(Ui.Button("Избранное",() => Open(Page.Favorites),"\uE734"));
        foreach (Button b in row.Children)
        {
            if (b.Content is not string) b.Width = 43;
            b.Height = 40;
            b.Padding = new Thickness(5,2,5,2);
            b.Margin = new Thickness(2);
            b.Background = b.BorderBrush = Brushes.Transparent;
            var scale = new ScaleTransform();
            b.LayoutTransform = scale;
            void Zoom(double z)
            {
                if (MotionScale == 0) return;
                var a = new DoubleAnimation(z,TimeSpan.FromMilliseconds(130*MotionScale));
                scale.BeginAnimation(ScaleTransform.ScaleXProperty,a);
                scale.BeginAnimation(ScaleTransform.ScaleYProperty,a);
            }
            b.MouseEnter += (_,_) => Zoom(1.13);
            b.MouseLeave += (_,_) => Zoom(1);
        }
        return new Border { Background = Ui.Paint("CardFill"), CornerRadius = new CornerRadius(22),
            Child = row, Height = 50, HorizontalAlignment = HorizontalAlignment.Center, Padding = new Thickness(10,0,10,0) };
    }

    private FrameworkElement ControlView()
    {
        var grid = new System.Windows.Controls.Primitives.UniformGrid { Columns = 3 };
        foreach (var (label,uri) in new[] { ("Wi-Fi","network-wifi"),("Bluetooth","bluetooth"),("Яркость","display"),
            ("Ночной свет","nightlight"),("Энергопитание","powersleep"),("Звук Windows","sound") })
        {
            var button = Ui.Button(label + "  ↗",() =>
            {
                try { Process.Start(new ProcessStartInfo("ms-settings:" + uri) { UseShellExecute = true }); }
                catch (Exception) { Feedback("Настройки Windows недоступны"); }
            });
            var icon = uri switch
            {
                "network-wifi" => Glyph.Network, "bluetooth" => Glyph.Bluetooth, "display" => "\uE706",
                "nightlight" => "\uE708", "powersleep" => Glyph.Battery, _ => Glyph.Volume
            };
            var title = Ui.Text(label + "  ↗", 13, true);
            title.TextAlignment = TextAlignment.Center;
            button.Content = Ui.Stack(Ui.Icon(icon, 23).WithMargin(new Thickness(0,0,0,8)), title);
            button.Margin = new Thickness(3);
            button.MinHeight = 68;
            grid.Children.Add(button);
        }
        return PageBody(Ui.Text("Центр управления",16,true),grid.WithMargin(new Thickness(0,10,0,10)),Ui.Stack(
            VolumeView(false), Ui.Row(QuickButton(QuickAction.Microphone),QuickButton(QuickAction.Quiet))));
    }
}
