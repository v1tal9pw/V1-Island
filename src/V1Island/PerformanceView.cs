using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Windows.Shapes;

namespace V1Island;

internal sealed partial class IslandWindow
{
    private UIElement PerformanceView()
    {
        var grid = new Grid();
        bool hasGpu = prefs.Hardware && File.Exists(System.IO.Path.Combine(Environment.SystemDirectory, "nvidia-smi.exe"));
        int columns = hasGpu ? 3 : 2;
        for (int i = 0; i < columns; i++)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            if (i < 2) grid.RowDefinitions.Add(new RowDefinition());
        }
        Action<double?> Chart(int index, string title, Brush ink, bool percent)
        {
            var value = Ui.Text("Сбор данных…", 13, true);
            value.Foreground = ink;
            var trace = new Polyline { Stroke = ink, StrokeThickness = 2, StrokeLineJoin = PenLineJoin.Round };
            var plot = new Grid { MinHeight = 66, ClipToBounds = true, Margin = new Thickness(0, 9, 0, 0) };
            foreach (var align in new[] { VerticalAlignment.Top, VerticalAlignment.Center, VerticalAlignment.Bottom })
                plot.Children.Add(new Border { Height = 1, VerticalAlignment = align, Background = Ui.Line });
            plot.Children.Add(trace);
            var card = Ui.Card(PageBody(Ui.Split(Ui.Text(title, 13, true), value), plot));
            card.Margin = new Thickness(4);
            Grid.SetRow(card, index / columns);
            Grid.SetColumn(card, index % columns);
            grid.Children.Add(card);
            var points = new Queue<double>();
            void Draw()
            {
                double maximum = percent ? 100 : Math.Max(1024, points.DefaultIfEmpty().Max());
                var path = new PointCollection();
                int n = 60 - points.Count;
                foreach (double point in points)
                    path.Add(new Point(n++ * plot.ActualWidth / 59, 2 + Math.Max(0, plot.ActualHeight - 4) * (1 - Math.Clamp(point / maximum, 0, 1))));
                trace.Points = path;
            }
            plot.SizeChanged += (_, _) => Draw();
            return sample =>
            {
                if (sample == null) { value.Text = "Нет данных"; return; }
                double v = sample.Value;
                value.Text = percent ? $"{v:F0}%" : v >= 1048576 ? $"{v / 1048576:F1} МБ/с" : $"{v / 1024:F0} КБ/с";
                if (points.Count >= 60) points.Dequeue();
                points.Enqueue(v);
                Draw();
            };
        }
        var cpu = Chart(0, "Процессор", Ui.Accent, true);
        var ram = Chart(1, "Память", Ui.Ink, true);
        var gpu = hasGpu ? Chart(2, "GPU", Ui.Accent, true) : null;
        var down = Chart(columns, "Получение", Ui.Ink, false);
        var up = Chart(columns + 1, "Отправка", Ui.Ink, false);
        if (hasGpu) Grid.SetColumnSpan(grid.Children[^1], 2);
        var view = PageBody(Ui.Split(Ui.Text("Нагрузка ПК", 16, true), Ui.Text("Последние 60 секунд", 12, quiet: true)), grid, prefs.Hardware ? HardwareView() : null);
        long timestamp = 0, received = 0, sent = 0;
        ulong total = 0, idle = 0;
        void Sample()
        {
            gpu?.Invoke(extras.GpuLoad);
            var memory = new Native.MemoryStatus { Size = (uint)Marshal.SizeOf<Native.MemoryStatus>() };
            ram(Native.GlobalMemoryStatusEx(ref memory) ? memory.Load : null);
            if (Native.GetSystemTimes(out var rest, out var kernel, out var user))
            {
                ulong ticks = kernel.Value + user.Value;
                if (total > 0 && ticks > total && rest.Value >= idle)
                    cpu(Math.Clamp(100 * (1 - (rest.Value - idle) / (double)(ticks - total)), 0, 100));
                total = ticks;
                idle = rest.Value;
            }
            else cpu(null);
            try
            {
                var stats = NetworkInterface.GetAllNetworkInterfaces().Where(n => n.OperationalStatus == OperationalStatus.Up &&
                    n.NetworkInterfaceType is NetworkInterfaceType.Ethernet or NetworkInterfaceType.Wireless80211)
                    .Select(n => n.GetIPStatistics()).ToArray();
                long rx = stats.Sum(n => n.BytesReceived), tx = stats.Sum(n => n.BytesSent);
                long now = Environment.TickCount64;
                if (timestamp > 0 && now > timestamp)
                {
                    down(rx >= received && stats.Length > 0 ? (rx - received) * 1000d / (now - timestamp) : null);
                    up(tx >= sent && stats.Length > 0 ? (tx - sent) * 1000d / (now - timestamp) : null);
                }
                (timestamp, received, sent) = (now, rx, tx);
            }
            catch (NetworkInformationException) { down(null); up(null); timestamp = 0; }
        }
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        timer.Tick += (_, _) => Sample();
        view.Loaded += (_, _) => { Sample(); timer.Start(); };
        view.Unloaded += (_, _) => timer.Stop();
        return view;
    }
}
