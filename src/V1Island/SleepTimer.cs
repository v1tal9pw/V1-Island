using System.Diagnostics;
using System.Windows.Media.Animation;

namespace V1Island;

internal sealed partial class IslandWindow
{
    private long? sleepDue;
    private long sleepStarted;
    private const double SleepBadgeWidth = 100;
    private SleepBadge? sleepBadge;

    private sealed class SleepBadge : Grid
    {
        private readonly TextBlock clock = Ui.Text("", 13, true);
        private readonly TextBlock moon = Ui.Icon("\uE708", 15, Ui.Accent);
        private readonly ScaleTransform remaining = new();
        private bool initialized;

        internal SleepBadge(bool shutdown)
        {
            Width = SleepBadgeWidth - 12;
            Margin = new Thickness(4, 0, 8, 0);
            Height = 24;
            VerticalAlignment = VerticalAlignment.Center;
            ToolTip = shutdown ? "Таймер сна · Выключение ПК" : "Таймер сна · Пауза музыки";
            moon.HorizontalAlignment = HorizontalAlignment.Left;
            clock.HorizontalAlignment = HorizontalAlignment.Right;
            Children.Add(moon);
            Children.Add(clock);
            var line = new Border { Background = Ui.Accent, RenderTransform = remaining, CornerRadius = new CornerRadius(1) };
            Children.Add(new Border { Height = 2, Background = Ui.Paint("TrackFill"),
                VerticalAlignment = VerticalAlignment.Bottom, Child = line, CornerRadius = new CornerRadius(1) });
        }

        internal void Refresh(TimeSpan time, long left, long total, double motion)
        {
            clock.Text = time.TotalHours >= 1
                ? $"{(int)time.TotalHours}:{time.Minutes:00}:{time.Seconds:00}"
                : $"{time.Minutes:00}:{time.Seconds:00}";
            double fraction = Math.Clamp((double)left / total, 0, 1);
            if (!initialized || motion <= 0) remaining.ScaleX = fraction;
            else remaining.BeginAnimation(ScaleTransform.ScaleXProperty,
                new DoubleAnimation(fraction, TimeSpan.FromMilliseconds(Math.Min(950, 850 * motion))));
            initialized = true;
            if (left <= 60000 && motion > 0)
                moon.BeginAnimation(OpacityProperty, new DoubleAnimation(1, .45, TimeSpan.FromMilliseconds(440))
                    { AutoReverse = true, FillBehavior = FillBehavior.Stop, EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } });
        }
    }
    private bool shutdownWhenDue;
    private string sleepResult = "";
    private TextBlock? sleepReadout;
    private TextBlock? sleepShortcut;

    private Button SleepButton()
    {
        var button = Ui.Button("Таймер сна", () => Open(Page.Sleep));
        sleepShortcut = Ui.Text("", 12, true);
        button.Content = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Children = { Ui.Icon("\uE708", 15).WithMargin(new Thickness(0,0,7,0)), sleepShortcut }
        };
        button.MinHeight = 32;
        UpdateSleepLabels();
        return button;
    }

    private void StartSleep(int minutes, bool shutdown)
    {
        sleepStarted = Environment.TickCount64;
        sleepDue = sleepStarted + minutes * 60000L;
        shutdownWhenDue = shutdown;
        sleepResult = "";
    }

    private void ExtendSleep()
    {
        if (sleepDue == null) return;
        sleepDue += 300000;
        UpdateSleepLabels();
    }

    private void CancelSleep()
    {
        if (sleepDue == null) return;
        sleepDue = null;
        sleepResult = "Таймер отменён";
        UpdateSleepLabels();
        if (sleepBadge != null || opened && page == Page.Sleep) Render();
    }

    private UIElement SleepView()
    {
        sleepReadout = Ui.Text("", sleepDue == null ? 20 : 28, true);
        sleepReadout.TextWrapping = TextWrapping.Wrap;
        var panel = Ui.Stack(Ui.Text("Таймер сна", 16, true), sleepReadout.WithMargin(new Thickness(0, 8, 0, 12)));
        if (sleepDue != null)
        {
            panel.Children.Add(Ui.Row(Ui.Button("Добавить 5 минут", ExtendSleep),
                Ui.Button("Отменить таймер", CancelSleep)));
        }
        else
        {
            var minutes = new TextBox { Text = "30", MaxLength = 4, Width = 84 };
            System.Windows.Automation.AutomationProperties.SetName(minutes, "Минут до срабатывания");
            var presets = new System.Windows.Controls.Primitives.UniformGrid { Columns = 5 };
            foreach (int count in new[] { 15, 30, 45, 60, 90 })
            {
                var preset = Ui.Button(count + " мин", () => minutes.Text = count.ToString());
                preset.Margin = new Thickness(0,0,5,0);
                preset.Padding = new Thickness(3,5,3,5);
                void SelectPreset()
                {
                    bool selected = int.TryParse(minutes.Text, out int value) && value == count;
                    preset.SetResourceReference(BackgroundProperty, selected ? "Accent" : "ButtonFill");
                    preset.SetResourceReference(ForegroundProperty, selected ? "OnAccent" : "Ink");
                }
                minutes.TextChanged += (_, _) => SelectPreset();
                SelectPreset();
                presets.Children.Add(preset);
            }
            panel.Children.Add(presets);
            panel.Children.Add(Ui.Row(minutes, Ui.Text("минут", 12, quiet: true)).WithMargin(new Thickness(0,10,0,0)));
            var confirm = Ui.Stack();
            void Start(bool shutdown)
            {
                if (!int.TryParse(minutes.Text, out int count) || count is < 1 or > 1440)
                { Feedback("Введите от 1 до 1440 минут"); return; }
                void Arm()
                {
                    if (!opened || page != Page.Sleep || sleepDue != null) return;
                    StartSleep(count, shutdown);
                    Open(Page.Sleep);
                }
                if (!shutdown) { Arm(); return; }
                confirm.Children.Clear();
                var warning = Ui.Text($"Выключить компьютер через {count} мин? Сохраните открытые документы.", 13, true);
                warning.TextWrapping = TextWrapping.Wrap;
                confirm.Children.Add(warning);
                confirm.Children.Add(Ui.Row(Ui.Button("Подтвердить выключение", Arm),
                    Ui.Button("Отмена", () => confirm.Children.Clear())).WithMargin(new Thickness(0, 7, 0, 0)));
            }
            minutes.TextChanged += (_, _) => confirm.Children.Clear();
            var pause = Ui.Button("Поставить музыку на паузу", () => Start(false));
            Ui.Primary(pause);
            panel.Children.Add(Ui.Row(pause, Ui.Button("Выключить ПК…", () => Start(true))).WithMargin(new Thickness(0, 6, 0, 5)));
            panel.Children.Add(confirm);
        }
        var detail = Ui.Text("Для паузы используется выбранный в острове плеер. При выходе из V1 Island таймер отменяется.", 12, quiet: true);
        detail.TextWrapping = TextWrapping.Wrap;
        panel.Children.Add(detail.WithMargin(new Thickness(0, 10, 0, 0)));
        UpdateSleepLabels();
        panel.VerticalAlignment = VerticalAlignment.Center;
        return Ui.Card(Columns(new Viewbox { Child = Emblem("\uE708", true), MaxWidth = 162, MaxHeight = 162 }, panel, .32));
    }

    private void UpdateSleepLabels()
    {
        if (sleepRailDot != null) sleepRailDot.Visibility = sleepDue.HasValue ? Visibility.Visible : Visibility.Hidden;
        string? active = null;
        if (sleepDue is { } due)
        {
            long left = Math.Max(0, due - Environment.TickCount64);
            var time = TimeSpan.FromSeconds(Math.Ceiling(left / 1000d));
            sleepBadge?.Refresh(time, left, due - sleepStarted, MotionScale);
            active = $"{(shutdownWhenDue ? "Выключение" : "Пауза")} · {(int)time.TotalHours:00}:{time.Minutes:00}:{time.Seconds:00}";
        }
        if (sleepReadout != null) sleepReadout.Text = active ?? (sleepResult.Length > 0 ? sleepResult : "Задайте время");
        if (sleepShortcut != null) sleepShortcut.Text = active ?? "Таймер сна";
    }

    private async Task CheckSleep()
    {
        UpdateSleepLabels();
        if (sleepDue is not { } due || Environment.TickCount64 < due || stopping) return;
        sleepDue = null;
        if (sleepBadge != null) Render();
        if (shutdownWhenDue)
        {
            if (Environment.TickCount64 - due > 30000)
                sleepResult = "Пропущенное выключение отменено";
            else
            {
                try
                {
                    using var request = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "shutdown.exe"), "/s /t 0")
                        { UseShellExecute = false, CreateNoWindow = true });
                    sleepResult = request == null ? "Выключение недоступно" : "Запрос отправлен в Windows";
                }
                catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
                { sleepResult = "Windows не приняла команду"; }
            }
        }
        else
        {
            bool paused = await media.Send("pause");
            if (sleepDue != null || stopping) return;
            sleepResult = paused ? "Плеер на паузе" : "Не удалось поставить плеер на паузу";
        }
        UpdateSleepLabels();
        if (opened && page == Page.Sleep) Render(animate: false);
    }
}
