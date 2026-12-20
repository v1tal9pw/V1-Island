using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Windows.Shapes;

namespace V1Island;

internal sealed partial class IslandWindow
{
    private UIElement PerformanceView()
    {
        var grid = new Grid();
        for (int i = 0; i < 2; i++)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        }
        Action<double?> Chart(int index, string title, Brush ink, bool percent)
        {
            var value = Ui.Text("Сбор данных…", 13, true);
            value.Foreground = ink;
            var trace = new Polyline { Stroke = ink, StrokeThickness = 2, StrokeLineJoin = PenLineJoin.Round };
            var plot = new Grid { Height = 66, ClipToBounds = true, Margin = new Thickness(0, 9, 0, 0) };
            foreach (var align in new[] { VerticalAlignment.Top, VerticalAlignment.Center, VerticalAlignment.Bottom })
                plot.Children.Add(new Border { Height = 1, VerticalAlignment = align, Background = Ui.Line });
            plot.Children.Add(trace);
            var card = Ui.Card(Ui.Stack(Ui.Split(Ui.Text(title, 13, true), value), plot));
            card.Margin = new Thickness(4);
            Grid.SetRow(card, index / 2);
            Grid.SetColumn(card, index % 2);
            grid.Children.Add(card);
            var points = new Queue<double>();
            void Draw()
            {
                double maximum = percent ? 100 : Math.Max(1024, points.DefaultIfEmpty().Max());
                var path = new PointCollection();
                int n = 60 - points.Count;
                foreach (double point in points)
                    path.Add(new Point(n++ * plot.ActualWidth / 59, 64 - 62 * Math.Clamp(point / maximum, 0, 1)));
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
        var ram = Chart(1, "Память", Ui.Solid(255, 195, 160, 255), true);
        var down = Chart(2, "Получение", Ui.Solid(255, 70, 220, 179), false);
        var up = Chart(3, "Отправка", Ui.Solid(255, 255, 184, 108), false);
        var view = Ui.Stack(Ui.Split(Ui.Text("Нагрузка ПК", 16, true), Ui.Text("Последние 60 секунд", 12, quiet: true)), grid);
        if (prefs.Hardware) view.Children.Add(HardwareView());
        long timestamp = 0, received = 0, sent = 0;
        ulong total = 0, idle = 0;
        void Sample()
        {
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
