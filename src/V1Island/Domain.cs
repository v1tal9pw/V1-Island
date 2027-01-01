using System.Globalization;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Data.Sqlite;

namespace V1Island;

internal static class Labels
{
    internal static readonly CultureInfo Culture = CultureInfo.GetCultureInfo("ru-RU");
    internal static readonly TimeZoneInfo Moscow = TimeZoneInfo.FindSystemTimeZoneById("Russian Standard Time");
    internal static readonly (Page Page, string Label)[] Navigation =
    [
        (Page.Player, "Плеер"), (Page.Home, "Домой"), (Page.Files, "Файлы"),
        (Page.Audio, "Микшер"), (Page.Buffer, "Буфер обмена"), (Page.Studio, "OBS Studio")
    ];
    internal static readonly (Page Page, string Label)[] ClickDestinations =
        [(Page.Dashboard, "Большая панель"), (Page.Writer, "Машинка"), (Page.Control, "Управление"), (Page.Actions, "Действия"), .. Navigation, (Page.Timer, "Таймер"), (Page.Notes, "Заметки"), (Page.Favorites, "Избранное"),
         (Page.Sleep, "Таймер сна"), (Page.Performance, "Нагрузка ПК")];
    internal static readonly (QuickAction Action, string Label)[] QuickActions =
    [
        (QuickAction.Favorites, "Избранное"), (QuickAction.Capture, "Снимок области"),
        (QuickAction.Performance, "Нагрузка ПК"), (QuickAction.Sleep, "Таймер сна"),
        (QuickAction.Quiet, "Не беспокоить"), (QuickAction.Microphone, "Микрофон"),
        (QuickAction.Sound, "Настройки звука Windows")
    ];
    internal static readonly string[] Widgets = ["Музыка", "Таймер", "Заметки", "Звук", "Заряд", "Погода", "Быстрые действия", "Мониторинг"];
    internal static readonly string[] Events = ["Громкость", "Аудиоустройства", "Микрофон", "Bluetooth", "Музыка", "Загрузки", "USB", "Сеть", "Питание", "Клавиатура", "Таймер", "Камера"];
}

internal enum QuickAction { Favorites, Capture, Performance, Sleep, Quiet, Microphone, Sound }
internal enum TransitionStyle { Smooth, Spring, Quick }
internal enum GlassColor { Graphite, Ocean, Violet, Amber, Emerald, Rose, Ice, Copper }

internal sealed class Preferences : IslandLayout
{
    internal Wf.Screen Display() => Wf.Screen.AllScreens.FirstOrDefault(x => x.DeviceName == Monitor) ??
        Wf.Screen.PrimaryScreen ?? Wf.Screen.AllScreens[0];

    internal double FitScale(Wf.Screen screen, double dpi, double width, double height, IslandState state, double multiplier = 1) =>
        Math.Min(ScaleFor(state) * multiplier, Math.Max(.55, Math.Min((screen.WorkingArea.Width / dpi - 12) / width,
            (screen.WorkingArea.Height / dpi - 12) / height)));

    internal double ScaleFor(IslandState state) => state switch
    {
        IslandState.Compact or IslandState.Idle => CapsuleZoom ?? Scale,
        IslandState.Dashboard or IslandState.Expanded => PanelZoom ?? Scale,
        _ => Scale
    };

    public double Horizontal { get; set; } = 50;
    public bool UpdatedCorners { get; set; }
    public GlassColor GlassColor { get; set; }
    public string Accent { get; set; } = "#6875FF";
    public bool ReducedMotion { get; set; }
    public string Monitor { get; set; } = "";
    public Dictionary<string, string> Shortcuts { get; set; } = [];
    public string Hotkey { get; set; } = "Alt+Space";
    public bool DoNotDisturb { get; set; }
    public bool GameMode { get; set; } = true;
    public bool AutoStart { get; set; }
    public WeatherPlace WeatherPlace { get; set; } = WeatherPlace.Default;
}

// Only these properties are shared through configuration files.
internal class IslandLayout
{
    public double? CapsuleZoom { get; set; }
    public double? PanelZoom { get; set; }
    public double Scale { get; set; } = 1;
    public double Flare { get; set; } = 34;
    public double Tint { get; set; } = .86;
    public double Radius { get; set; } = 36;
    public double CapsuleRadius { get; set; } = 10;
    public double CapsuleScale { get; set; } = 1;
    public bool FixedPanel { get; set; } = true;
    public double DashboardWidth { get; set; } = 680;
    private bool? autoTiles;
    public bool AutoTiles
    {
        get => autoTiles ?? (OppositeColumn.Count == 0 && Order.SequenceEqual(Labels.Widgets));
        set => autoTiles = value;
    }
    public bool AutoNavigation { get; set; } = true;
    public double DashboardHeight { get; set; } = 480;
    public bool WhiteTheme { get; set; }
    public double GlassEdge { get; set; } = .32;
    public double Motion { get; set; } = 1;
    public TransitionStyle Transition { get; set; } = TransitionStyle.Spring;
    public double OpenDuration { get; set; } = 360;
    public double CloseDuration { get; set; } = 270;
    public double HoverDelay { get; set; } = 240;
    public double HideDelay { get; set; } = 550;
    public double RevealWidth { get; set; } = 120;
    public double RevealHeight { get; set; } = 12;
    public double TrackRadius { get; set; } = 14;
    public double NoticeRadius { get; set; } = 14;
    internal double NotificationRadius(bool track) => track ? TrackRadius : NoticeRadius;
    public double TrackNoticeScale { get; set; } = 1;
    public double TrackNoticeWidth { get; set; } = 360;
    public double NoticeWidth { get; set; } = 328;
    public double NoticeScale { get; set; } = 1;
    internal (double Width, double Height) NoticeSize(bool track) =>
        track ? (Math.Clamp(TrackNoticeWidth, 270, 560), 112) : (Math.Clamp(NoticeWidth, 240, 560), 66);
    internal double NoticeMultiplier(bool track) => Math.Clamp(track ? TrackNoticeScale : NoticeScale, .65, 1.6);

    public double? TrackSeconds { get; set; }
    internal double DurationFor(bool track) => track ? TrackSeconds ?? NoticeSeconds : NoticeSeconds;
    public double NoticeSeconds { get; set; } = 3;
    public bool Acrylic { get; set; } = false;
    public bool Hardware { get; set; }
    public bool WakeOnEvents { get; set; } = true;
    public bool TimerSound { get; set; } = true;
    public List<string> Order { get; set; } = [.. Labels.Widgets];
    public HashSet<string> OppositeColumn { get; set; } = [];
    public Page ClickPage { get; set; } = Page.Home;
    internal (Page Page, string Label) ClickTarget =>
        Labels.ClickDestinations.FirstOrDefault(item => item.Page == ClickPage, Labels.ClickDestinations[0]);
    public bool ShowCapsuleFiles { get; set; } = true;
    public List<string> CapsuleButtons { get; set; } = [];
    internal IEnumerable<CapsuleItem> SelectedCapsuleItems => CapsuleButtons.Distinct()
        .Select(id => CapsuleItem.Options.FirstOrDefault(item => item.Id == id)).OfType<CapsuleItem>();
    public HashSet<QuickAction> PinnedActions { get; set; } = [];
    public List<Page> BarOrder { get; set; } = [];
    public bool ClassicHome { get; set; }
    public bool ShowDock { get; set; } = true;
    public bool ShowGraph { get; set; } = true;
    public bool ShowLevel { get; set; } = true;
    public HashSet<Page> HiddenButtons { get; set; } = [];
    public HashSet<string> Hidden { get; set; } = [];
    public HashSet<string> SilentEvents { get; set; } = [];
}

internal sealed record Note(long Id, string Text, int Color);
internal sealed record Todo(long Id, string Text, bool Done, int Priority, int Position);
internal sealed record ClockState(DateTimeOffset? End, double Seconds, double Initial, string Mode, bool Rest);
internal sealed record Notice(string Category, string Title, string Detail, string Icon, int Priority = 1, double? Progress = null, string? Key = null, bool? MicMuted = null)
{
    internal string Identity => Key ?? Category;
}

internal sealed class Store : IDisposable
{
    private readonly SqliteConnection connection;
    internal Store()
    {
        string path = Environment.GetEnvironmentVariable("V1ISLAND_DATA_DIR")
            ?? (File.Exists(Path.Combine(AppContext.BaseDirectory, "portable.flag"))
                ? Path.Combine(AppContext.BaseDirectory, "data")
                : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "V1 Island"));
        Directory.CreateDirectory(path);
        connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = Path.Combine(path, "island.db"), Pooling = false }.ToString());
        connection.Open();
        Run("""
            PRAGMA journal_mode=WAL;
            CREATE TABLE IF NOT EXISTS state (key TEXT PRIMARY KEY, value TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS notes (id INTEGER PRIMARY KEY AUTOINCREMENT, text TEXT NOT NULL, color INTEGER NOT NULL DEFAULT 0);
            CREATE TABLE IF NOT EXISTS tasks (id INTEGER PRIMARY KEY AUTOINCREMENT, text TEXT NOT NULL, done INTEGER NOT NULL DEFAULT 0,
            priority INTEGER NOT NULL DEFAULT 0, pos INTEGER NOT NULL);
            """);
    }

    private SqliteCommand Command(string sql, params (string Name, object Value)[] parameters)
    {
        var command = connection.CreateCommand();
        command.CommandText = sql;
        foreach (var (name, value) in parameters) command.Parameters.AddWithValue(name, value);
        return command;
    }

    private void Run(string sql, params (string, object)[] values)
    {
        using var command = Command(sql, values);
        command.ExecuteNonQuery();
    }

    internal T? Read<T>(string key)
    {
        using var command = Command("SELECT value FROM state WHERE key=$key", ("$key", key));
        return command.ExecuteScalar() is string json ? JsonSerializer.Deserialize<T>(json) : default;
    }

    internal void Write<T>(string key, T value) => Run("INSERT OR REPLACE INTO state VALUES ($key,$value)",
        ("$key", key), ("$value", JsonSerializer.Serialize(value)));

    internal void WriteProfileSwitch(Preferences prefs, string key, ProfileLibrary profiles) =>
        Run("INSERT OR REPLACE INTO state VALUES ('preferences',$prefs),($key,$profiles)",
            ("$prefs", JsonSerializer.Serialize(prefs)), ("$key", key), ("$profiles", JsonSerializer.Serialize(profiles)));

    internal void WriteRenamedShelf(string[] paths, List<Favorite> favorites) =>
        Run("INSERT OR REPLACE INTO state VALUES ('file-shelf',$paths),('favorites',$favorites)",
            ("$paths", JsonSerializer.Serialize(paths)), ("$favorites", JsonSerializer.Serialize(favorites)));

    internal List<Note> Notes()
    {
        using var command = Command("SELECT id,text,color FROM notes ORDER BY id");
        using var reader = command.ExecuteReader();
        var result = new List<Note>();
        while (reader.Read()) result.Add(new(reader.GetInt64(0), reader.GetString(1), reader.GetInt32(2)));
        return result;
    }

    internal void AddNote(string text) => Run("INSERT INTO notes(text) VALUES ($text)", ("$text", text));
    internal void SaveNote(long id, string text) => Run("UPDATE notes SET text=$text WHERE id=$id", ("$id", id), ("$text", text));
    internal void ColorNote(long id, int color) => Run("UPDATE notes SET color=$color WHERE id=$id", ("$id", id), ("$color", color));
    internal void DeleteNote(long id) => Run("DELETE FROM notes WHERE id=$id", ("$id", id));

    internal List<Todo> Tasks()
    {
        using var command = Command("SELECT id,text,done,priority,pos FROM tasks ORDER BY pos,id");
        using var reader = command.ExecuteReader();
        var result = new List<Todo>();
        while (reader.Read()) result.Add(new(reader.GetInt64(0), reader.GetString(1), reader.GetBoolean(2), reader.GetInt32(3), reader.GetInt32(4)));
        return result;
    }

    internal void AddTask(string text) => Run("INSERT INTO tasks(text,pos) SELECT $text,coalesce(max(pos),0)+1 FROM tasks", ("$text", text));
    internal void SetDone(long id, bool done) => Run("UPDATE tasks SET done=$done WHERE id=$id", ("$id", id), ("$done", done));
    internal void SetPriority(long id, int priority) => Run("UPDATE tasks SET priority=$priority WHERE id=$id", ("$id", id), ("$priority", priority));
    internal void Swap(Todo a, Todo b) => Run("UPDATE tasks SET pos=CASE WHEN id=$a THEN $bpos ELSE $apos END WHERE id IN ($a,$b)",
        ("$a", a.Id), ("$b", b.Id), ("$apos", a.Position), ("$bpos", b.Position));
    internal void ClearTasks() => Run("DELETE FROM tasks WHERE done=1");
    public void Dispose() => connection.Dispose();
}

internal sealed class Countdown : ObservableObject, IDisposable
{
    private readonly Store store;
    private readonly DispatcherTimer timer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(1) };
    internal ClockState? State { get; private set; }
    internal event Action? Changed;
    internal event Action<string>? Completed;
    internal TimeSpan Remaining => State is not { } s ? TimeSpan.Zero :
        TimeSpan.FromSeconds(Math.Max(0, s.End is { } end ? (end - DateTimeOffset.UtcNow).TotalSeconds : s.Seconds));
    internal string Display
    {
        get
        {
            var rounded = TimeSpan.FromSeconds(Math.Ceiling(Remaining.TotalSeconds));
            return rounded.TotalHours >= 1 ? $"{(int)rounded.TotalHours}:{rounded.Minutes:00}:{rounded.Seconds:00}" : rounded.ToString(@"mm\:ss");
        }
    }

    public Countdown(Store store)
    {
        this.store = store;
        State = store.Read<ClockState>("timer");
        timer.Tick += (_, _) => Tick();
    }

    internal void ResumeAfterLaunch() => Tick();

    private void Tick()
    {
        if (State is { End: not null } s && Remaining <= TimeSpan.Zero)
        {
            if (s.Mode == "Pomodoro" && !s.Rest) Set(NewState(300, s.Mode, true));
            else Set(null);
            Completed?.Invoke(s.Mode == "Pomodoro" ? s.Rest ? "Перерыв завершён" : "Время отдохнуть · 5 минут" : "Таймер завершён");
        }
        else
        {
            timer.IsEnabled = State?.End != null;
            Changed?.Invoke();
        }
    }

    internal void Start(int minutes, string mode = "Таймер") => Set(NewState(minutes * 60, mode));
    internal void AddMinute()
    {
        if (State is not { } current) { Start(1); return; }
        double seconds = Math.Min(86400, Remaining.TotalSeconds + 60);
        Set(current with { Seconds = seconds, End = current.End == null ? null : DateTimeOffset.UtcNow.AddSeconds(seconds),
            Initial = Math.Min(86400, current.Initial + 60) });
    }
    internal void Toggle()
    {
        if (State is not { } current) return;
        Set(current.End == null ? current with { End = DateTimeOffset.UtcNow.AddSeconds(current.Seconds) }
            : current with { End = null, Seconds = Remaining.TotalSeconds });
    }
    internal void Reset()
    {
        if (State is { } s) Set(s with { Seconds = s.Initial, End = null });
    }
    internal void Cancel() => Set(null);

    public void Dispose() => timer.Stop();

    private static ClockState NewState(double seconds, string mode, bool rest = false) =>
        new(DateTimeOffset.UtcNow.AddSeconds(seconds), seconds, seconds, mode, rest);

    private void Set(ClockState? value)
    {
        store.Write("timer", value);
        State = value;
        timer.IsEnabled = value?.End != null;
        OnPropertyChanged(nameof(State));
        Changed?.Invoke();
    }
}
