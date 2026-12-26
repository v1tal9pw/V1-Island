namespace V1Island;

internal sealed record RunningTime(string Label, DateTimeOffset? Since, double Seconds, bool Stopwatch)
{
    internal double Value
    {
        get
        {
            double elapsed = Since is { } start ? (DateTimeOffset.UtcNow - start).TotalSeconds : 0;
            return Math.Max(0, Seconds + (Stopwatch ? elapsed : -elapsed));
        }
    }
}

internal sealed partial class IslandWindow
{
    private List<RunningTime>? clocks;
    private Action? showTimes;

    private static string ClockText(RunningTime c)
    {
        var time = TimeSpan.FromSeconds(c.Value);
        return $"{(long)time.TotalHours:00}:{time.Minutes:00}:{time.Seconds:00}";
    }

    private void CheckTimes()
    {
        clocks ??= store.Read<List<RunningTime>>("clocks") ?? [];
        foreach (var done in clocks.Where(c => !c.Stopwatch && c.Value <= 0).ToArray())
        {
            clocks.Remove(done);
            store.Write("clocks",clocks);
            Enqueue(new("Таймер",done.Label,"Время вышло",Glyph.Timer,4,Key:"clock."+done.Label));
            if (prefs.TimerSound && !prefs.DoNotDisturb && !hiddenByGame) System.Media.SystemSounds.Exclamation.Play();
        }
        showTimes?.Invoke();
        if (compactTimer != null && countdown.State == null && expandedHover && activeNotice == null)
        {
            if (clocks.Count == 0) Render();
            else compactTimer.Text = ClockText(clocks[0]);
        }
    }

    private FrameworkElement TimeTools()
    {
        clocks ??= store.Read<List<RunningTime>>("clocks") ?? [];
        var label = new TextBox { MaxLength = 36 };
        var input = new TextBox { MaxLength = 24 };
        void Add(bool watch)
        {
            double seconds = 0;
            if (!watch)
            {
                if (int.TryParse(input.Text,out int minutes) && minutes is > 0 and <= 525600) seconds = minutes*60;
                else if (DateTimeOffset.TryParse(input.Text,Labels.Culture,System.Globalization.DateTimeStyles.AssumeLocal,out var date))
                    seconds = (date-DateTimeOffset.UtcNow).TotalSeconds;
                if (seconds <= 0) { Feedback("Введите минуты или дату в формате 31.12.2027 18:00"); return; }
            }
            clocks.Add(new(string.IsNullOrWhiteSpace(label.Text) ? watch ? "Секундомер" : "Событие" : label.Text,
                DateTimeOffset.UtcNow,seconds,watch));
            label.Clear();
            input.Clear();
            Feedback("");
            Save();
        }
        var rows = Ui.Stack();
        var values = new List<TextBlock>();
        void Save()
        {
            store.Write("clocks",clocks);
            Build();
        }
        void Build()
        {
            values.Clear();
            rows.Children.Clear();
            foreach (var c in clocks)
            {
                var timer = Ui.Text("",16,true);
                System.Windows.Documents.Typography.SetNumeralAlignment(timer,FontNumeralAlignment.Tabular);
                values.Add(timer);
                var toggle = Ui.Button(c.Since == null ? "Продолжить" : "Пауза",() =>
                {
                    clocks[clocks.IndexOf(c)] = c with { Since = c.Since == null ? DateTimeOffset.UtcNow : null, Seconds = c.Value };
                    Save();
                },c.Since == null ? Glyph.Play : Glyph.Pause);
                rows.Children.Add(Ui.Split(Ui.Text(c.Label),Ui.Row(timer,toggle,
                    Ui.Button("Удалить",()=> { clocks.Remove(c); Save(); },Glyph.Close))));
            }
            Tick();
        }
        void Tick()
        {
            if (values.Count != clocks.Count) { Build(); return; }
            for (int i=0;i<values.Count;i++)
            {
                values[i].Text = ClockText(clocks[i]);
            }
        }
        input.KeyDown += (_,e) => { if (e.Key == Key.Enter) Add(false); };
        showTimes = Tick;
        Build();
        var fields = Ui.Split(Columns(Ui.Hint(label,"Событие"),Ui.Hint(input,"Мин. или дата и время"),.42),
            Ui.Row(Ui.Button("+ Таймер",()=>Add(false)),Ui.Button("+ Секундомер",()=>Add(true)))
                .WithMargin(new Thickness(8,0,0,0)));
        var hint = Ui.Text("Для таймера укажите минуты или дату со временем. Для секундомера достаточно названия.", 12, quiet:true);
        hint.TextWrapping = TextWrapping.Wrap;
        var extrasPanel = Ui.Stack(Ui.Text("Дополнительные таймеры и секундомеры", 15, true),
            hint.WithMargin(new Thickness(0,5,0,12)), fields, rows);
        extrasPanel.VerticalAlignment = VerticalAlignment.Center;
        return Ui.Scroll(PageBody(TimerView(true), Ui.Card(extrasPanel)));
    }
}
