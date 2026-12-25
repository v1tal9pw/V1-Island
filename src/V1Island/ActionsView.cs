using System.Windows.Automation;
using System.Windows.Controls.Primitives;
using System.Windows.Media.Animation;

namespace V1Island;

internal sealed partial class IslandWindow
{
    private Action? refreshActionTimers;

    private FrameworkElement ActionsView()
    {
        var grid = new Grid { MaxHeight = 490, Margin = new Thickness(1, 0, 1, 2) };
        void Row(FrameworkElement child, double weight, double minHeight)
        {
            Grid.SetRow(child,grid.RowDefinitions.Count);
            grid.RowDefinitions.Add(new RowDefinition
            {
                Height = weight == 0 ? GridLength.Auto : new GridLength(weight,GridUnitType.Star),
                MinHeight = minHeight
            });
            grid.Children.Add(child);
        }

        clockDisplay = Ui.Text("", 15, true, true);
        System.Windows.Documents.Typography.SetNumeralAlignment(clockDisplay,FontNumeralAlignment.Tabular);
        Row(Ui.Split(Ui.Text("Быстрые действия",19,true),clockDisplay)
            .WithMargin(new Thickness(6,1,6,9)),0,36);

        var switches = new UniformGrid { Columns = 2, Margin = new Thickness(-5,0,-5,0) };
        switches.Children.Add(ActionSwitch(true));
        switches.Children.Add(ActionSwitch(false));
        Row(switches, .84, 72);

        var shortcuts = new UniformGrid { Columns = 4, Margin = new Thickness(0,5,0,5) };
        foreach (var (action,label,icon) in new[]
        {
            (QuickAction.Capture,"Снимок области",Glyph.Camera),
            (QuickAction.Sound,"Звук Windows",Glyph.Volume),
            (QuickAction.Favorites,"Избранное","\uE734"),
            (QuickAction.Performance,"Нагрузка ПК","\uE9D9")
        })
        {
            var button = QuickButton(action);
            button.Background = button.BorderBrush = Brushes.Transparent;
            button.Padding = new Thickness(0);
            button.ToolTip = label;
            var badge = Ui.Tile(icon,Ui.Ink,42);
            badge.HorizontalAlignment = HorizontalAlignment.Center;
            badge.CornerRadius = new CornerRadius(21);
            var text = Ui.Text(label,12);
            text.HorizontalAlignment = HorizontalAlignment.Center;
            button.Content = Ui.Stack(badge,text.WithMargin(new Thickness(0,7,0,0)));
            shortcuts.Children.Add(button);
        }
        Row(shortcuts,1.08,86);

        var items = Favorites();
        if (items.Count > 0)
        {
            var pinned = new StackPanel { Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0,0,0,8) };
            foreach (var item in items.Take(4))
            {
                var app = FavoriteButton(item);
                app.MaxWidth = 128;
                pinned.Children.Add(app.WithMargin(new Thickness(3,0,3,0)));
            }
            Row(pinned,0,38);
        }

        var timers = new UniformGrid { Columns = 2, Margin = new Thickness(-5,0,-5,0) };
        var timer = ActionTimer(false);
        var sleep = ActionTimer(true);
        timers.Children.Add(timer.View);
        timers.Children.Add(sleep.View);
        Row(timers,1.25,117);
        refreshActionTimers = () => { timer.Refresh(); sleep.Refresh(); };
        refreshActionTimers();
        return grid;
    }

    private Button ActionSwitch(bool microphone)
    {
        var title = microphone ? "Микрофон" : "Не беспокоить";
        var button = Ui.Button(title,() =>
        {
            if (microphone) audio.ToggleMute(true);
            else ToggleDoNotDisturb();
        });
        button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        button.Margin = new Thickness(5,0,5,0);
        button.Padding = new Thickness(15,6,15,6);
        button.Resources["ButtonRadius"] = new CornerRadius(17);
        button.Resources["HoverRadius"] = new CornerRadius(16);
        var status = Ui.Text("",12,quiet:true);
        var icon = Ui.Icon(microphone ? Glyph.Mic : "\uE7ED",21);
        var knob = new Border { Width=16, Height=16, CornerRadius=new CornerRadius(8),
            HorizontalAlignment=HorizontalAlignment.Left, Margin=new Thickness(3,0,0,0) };
        var track = new Border { Width=39, Height=22, CornerRadius=new CornerRadius(11), Child=knob,
            VerticalAlignment=VerticalAlignment.Center, Margin=new Thickness(6,0,0,0) };
        var slide = new TranslateTransform();
        knob.RenderTransform = slide;
        var labels = Ui.Stack(Ui.Text(title,14,true),status.WithMargin(new Thickness(0,3,0,0)));
        var content = new DockPanel();
        var mark = MicMark(icon,out var slash);
        mark.Width = mark.Height = 23;
        mark.VerticalAlignment = VerticalAlignment.Center;
        DockPanel.SetDock(mark,Dock.Left);
        content.Children.Add(mark);
        content.Children.Add(labels.WithMargin(new Thickness(12,0,0,0)));
        button.Content = Ui.Split(content,track);
        bool? previous = null;
        void Sync(bool? muted)
        {
            bool enabled = microphone ? muted == false : prefs.DoNotDisturb;
            bool available = !microphone || muted.HasValue;
            if (previous == enabled && available) return;
            status.Text = !available ? "Недоступен" : enabled ? "Включён" : "Выключен";
            button.IsEnabled = available;
            button.ToolTip = !available ? "Микрофон недоступен" :
                microphone ? enabled ? "Выключить микрофон" : "Включить микрофон" :
                enabled ? "Включить уведомления" : "Отключить уведомления";
            ToolTipService.SetShowOnDisabled(button,true);
            SetMicMark(mark,slash,microphone && muted == true,previous.HasValue);
            slash.Stroke = Ui.Solid(255,235,74,89);
            icon.Foreground = microphone && muted == true ? Ui.Solid(255,235,74,89) : Ui.Ink;
            button.Background = Ui.Paint("CardFill");
            button.BorderBrush = Ui.Line;
            track.Background = enabled ? Ui.Ink : Ui.Paint("TrackFill");
            knob.Background = enabled ? Ui.Paint("WindowFill") : Ui.Muted;
            double start = slide.X;
            slide.X = enabled ? 17 : 0;
            slide.BeginAnimation(TranslateTransform.XProperty,previous == null || MotionScale == 0 ? null :
                new DoubleAnimation(start,slide.X,TimeSpan.FromMilliseconds(145*MotionScale))
                { EasingFunction=new CubicEase { EasingMode=EasingMode.EaseOut }, FillBehavior=FillBehavior.Stop });
            previous = available ? enabled : null;
            AutomationProperties.SetItemStatus(button,status.Text);
        }
        if (microphone) microphoneIndicators.Add(Sync);
        Sync(audio.MicMuted);
        return button;
    }

    private (Border View, Action Refresh) ActionTimer(bool sleep)
    {
        var name = sleep ? "Таймер сна" : "Таймер";
        var open = Ui.Button(name,()=>Open(sleep ? Page.Sleep : Page.Timer));
        open.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        open.Background = open.BorderBrush = Brushes.Transparent;
        open.Padding = new Thickness(3,0,3,0);
        var heading = new StackPanel { Orientation=Orientation.Horizontal, Children={
            Ui.Icon(sleep ? "\uE708" : Glyph.Timer,16),Ui.Text(name,14,true).WithMargin(new Thickness(9,0,0,0)) } };
        open.Content = Ui.Split(heading,Ui.Icon(Glyph.Arrow,12,Ui.Muted));
        var details = Ui.Text("",13,quiet:true);
        var meter = new ScaleTransform(0,1);
        var progress = new Border
        {
            Height=2, Margin=new Thickness(4,0,4,43), VerticalAlignment=VerticalAlignment.Bottom,
            Background=Ui.Paint("TrackFill"), Visibility=Visibility.Hidden,
            Child=new Border { Background=Ui.Meter, RenderTransform=meter }
        };
        System.Windows.Documents.Typography.SetNumeralAlignment(details,FontNumeralAlignment.Tabular);
        var choices = new UniformGrid { Rows=1 };
        var content = new Grid();
        open.VerticalAlignment = VerticalAlignment.Top;
        choices.VerticalAlignment = VerticalAlignment.Bottom;
        content.Children.Add(open);
        content.Children.Add(details.WithMargin(new Thickness(5,0,0,13)));
        content.Children.Add(progress);
        content.Children.Add(choices);
        var card = Ui.Card(content);
        card.Margin = new Thickness(5,0,5,0);
        card.Padding = new Thickness(11,10,11,13);
        bool? wasRunning = null, wasPaused = null;
        void Refresh()
        {
            bool running = sleep ? sleepDue.HasValue : countdown.State != null;
            bool paused = !sleep && countdown.State is { End:null };
            if (sleep && sleepDue is long due)
            {
                var left = TimeSpan.FromSeconds(Math.Max(0,Math.Ceiling((due-Environment.TickCount64)/1000d)));
                details.Text = $"{(int)left.TotalHours:00}:{left.Minutes:00}:{left.Seconds:00}  ·  {(shutdownWhenDue ? "Выкл. ПК" : "Пауза музыки")}";
                meter.ScaleX = Math.Clamp((due-Environment.TickCount64)/(double)Math.Max(1,due-sleepStarted),0,1);
            }
            else if (!sleep && countdown.State is { } current)
            {
                details.Text = countdown.Display + (paused ? "  ·  Пауза" : current.Mode == "Pomodoro" ? "  ·  Pomodoro" : "");
                meter.ScaleX = Math.Clamp(countdown.Remaining.TotalSeconds/Math.Max(1,current.Initial),0,1);
            }
            else details.Text = sleep ? "Поставить музыку на паузу" : "Запустить отсчёт";
            if (wasRunning == running && wasPaused == paused) return;
            details.FontSize = running ? sleep ? 16 : 18 : 13;
            details.FontWeight = running ? FontWeights.SemiBold : FontWeights.Normal;
            details.Foreground = running ? Ui.Ink : Ui.Muted;
            progress.Visibility = running ? Visibility.Visible : Visibility.Hidden;
            wasRunning = running;
            wasPaused = paused;
            choices.Children.Clear();
            void Add(string label,Action run,string? glyph=null)
            {
                var b = Ui.Button(label,run,glyph);
                b.Margin = new Thickness(3,0,3,0);
                b.Padding = new Thickness(2,0,2,0);
                b.Height = 33;
                choices.Children.Add(b);
            }
            if (!running)
            {
                foreach (int minutes in sleep ? new[]{15,30,60} : new[]{5,10,25})
                    Add(minutes+" мин",() =>
                    {
                        if (sleep && sleepDue == null) StartSleep(minutes,false);
                        if (!sleep && countdown.State == null) countdown.Start(minutes);
                        Refresh();
                    });
            }
            else if (sleep)
            {
                Add("+5 мин",()=>{ ExtendSleep(); Refresh(); });
                Add("Отменить",()=>{ CancelSleep(); Refresh(); });
            }
            else
            {
                Add(paused ? "Продолжить" : "Пауза",countdown.Toggle,paused ? Glyph.Play : Glyph.Pause);
                Add("+1 мин",countdown.AddMinute);
                Add("Отменить таймер",countdown.Cancel,Glyph.Close);
            }
        }
        return (card,Refresh);
    }
}
