using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace V1Island;

internal sealed record IslandProfile(string Name, IslandLayout Layout);
internal sealed record ProfileLibrary(List<IslandProfile> Saved, IslandLayout? Previous);

internal static class IslandProfiles
{
    internal const int NameLimit = 48;
    internal const int FileLimit = 64 * 1024;
    private sealed record Document(int Version, IslandProfile Profile);
    private static readonly JsonSerializerOptions Format = new()
    {
        TypeInfoResolver = new DefaultJsonTypeInfoResolver().WithAddedModifier(info =>
        {
            if (info.Type == typeof(IslandLayout))
                foreach (var property in info.Properties) property.IsRequired = true;
        }),
        WriteIndented = true,
        MaxDepth = 8,
        AllowDuplicateProperties = false,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        Converters = { new JsonStringEnumConverter(allowIntegerValues: false) }
    };

    internal static Preferences Minimal() => new()
    {
        FixedPanel = false, DashboardWidth = 600, DashboardHeight = 360,
        Radius = 22, Flare = 18, CapsuleScale = .94, GlassEdge = .16,
        ShowGraph = false, ShowDock = false, ShowLevel = true, ShowCapsuleFiles = true,
        HiddenButtons = IslandWindow.Tabs.Select(t => t.Page)
            .Where(p => p is not (Page.Home or Page.Player or Page.Timer or Page.Files or Page.Dashboard)).ToHashSet(),
        Hidden = Labels.Widgets.Where(w => w is not ("Музыка" or "Таймер" or "Звук")).ToHashSet(),
        SilentEvents = Labels.Events.Where(e => e is not ("Музыка" or "Таймер")).ToHashSet(),
        WakeOnEvents = false, Transition = TransitionStyle.Smooth, Motion = .8
    };

    internal static IslandLayout Expanded() => new()
    {
        DashboardWidth = 880, DashboardHeight = 580, Radius = 38,
        Acrylic = true, Tint = .79, GlassEdge = .58, Hardware = true,
        CapsuleButtons = ["Microphone", "Timer", "Favorites"],
        PinnedActions = [QuickAction.Capture, QuickAction.Quiet, QuickAction.Sleep]
    };

    internal static IslandLayout Snapshot(IslandLayout source) =>
        JsonSerializer.Deserialize<IslandLayout>(JsonSerializer.SerializeToUtf8Bytes<IslandLayout>(source))!;

    internal static void CopyTo(IslandLayout source, Preferences target)
    {
        // The live object is shared with the settings window and its preview.
        var copy = Snapshot(source);
        foreach (var field in typeof(IslandLayout).GetProperties())
            field.SetValue(target, field.GetValue(copy));
    }

    internal static bool Matches(IslandLayout a, IslandLayout b) =>
        JsonSerializer.Serialize<IslandLayout>(a) == JsonSerializer.Serialize<IslandLayout>(b);

    internal static string CleanName(string name)
    {
        name = name.Trim();
        if (name.Length is 0 or > NameLimit || name.Any(char.IsControl))
            throw new InvalidDataException("Введите название от 1 до 48 символов.");
        return name;
    }

    internal static byte[] Export(IslandProfile profile) =>
        JsonSerializer.SerializeToUtf8Bytes(new Document(1, profile), Format);

    internal static IslandProfile Import(Stream file)
    {
        var bytes = new byte[FileLimit + 1];
        int length = file.ReadAtLeast(bytes, bytes.Length, throwOnEndOfStream: false);
        if (length > FileLimit) throw new InvalidDataException("Файл конфига больше 64 КБ.");
        var doc = JsonSerializer.Deserialize<Document>(bytes.AsSpan(0, length), Format);
        if (doc?.Version != 1) throw new InvalidDataException("Версия конфига не поддерживается.");
        var p = doc.Profile.Layout;
        static bool Within(double v, double min, double max) => v >= min && v <= max;
        static bool Allowed<T>(IEnumerable<T> values, IEnumerable<T> options) =>
            values.Distinct().Count() == values.Count() && !values.Except(options).Any();
        var tabs = IslandWindow.Tabs.Select(t => t.Page);
        if (!Within(p.Scale, .65, 1.35) || !Within(p.CapsuleZoom ?? 1, .65, 1.35)
            || !Within(p.PanelZoom ?? 1, .65, 1.35) || !Within(p.CapsuleScale, .8, 1.3)
            || !Within(p.Flare, 0, 60) || !Within(p.Tint, .4, 1) || !Within(p.GlassEdge, 0, 1.6)
            || !Within(p.Radius, 0, 48) || !Within(p.CapsuleRadius, 6, 32)
            || !Within(p.DashboardWidth, 600, 920) || !Within(p.DashboardHeight, 360, 720)
            || !Within(p.Motion, 0, 1.8) || !Within(p.OpenDuration, 100, 650) || !Within(p.CloseDuration, 100, 650)
            || !Within(p.HoverDelay, 0, 900) || !Within(p.HideDelay, 100, 1800)
            || !Within(p.RevealWidth, 60, 300) || !Within(p.RevealHeight, 4, 36)
            || !Within(p.TrackRadius, 0, 56) || !Within(p.NoticeRadius, 0, 33)
            || !Within(p.TrackNoticeScale, .65, 1.6) || !Within(p.NoticeScale, .65, 1.6)
            || !Within(p.TrackNoticeWidth, 270, 560) || !Within(p.NoticeWidth, 240, 560)
            || !Within(p.NoticeSeconds, 2, 4) || !Within(p.TrackSeconds ?? 3, 2, 4)
            || !Enum.IsDefined(p.Transition) || !Labels.ClickDestinations.Any(t => t.Page == p.ClickPage)
            || !Allowed(p.BarOrder, tabs) || !Allowed(p.HiddenButtons, tabs.Where(t => t != Page.Dashboard))
            || !Allowed(p.PinnedActions, Enum.GetValues<QuickAction>())
            || !Allowed(p.CapsuleButtons, CapsuleItem.Options.Select(i => i.Id))
            || !Allowed(p.Order, Labels.Widgets) || p.Order.Count != Labels.Widgets.Length
            || !Allowed(p.Hidden, Labels.Widgets) || !Allowed(p.OppositeColumn, Labels.Widgets)
            || !Allowed(p.SilentEvents, Labels.Events))
            throw new InvalidDataException("Конфиг содержит неизвестные элементы или недопустимые размеры.");
        return doc.Profile with { Name = CleanName(doc.Profile.Name) };
    }
}

internal sealed partial class IslandWindow
{
    private const string ProfilesKey = "island-profiles";
    internal ProfileLibrary ReadProfiles() => store.Read<ProfileLibrary>(ProfilesKey) ?? new([], null);
    internal void SaveProfiles(ProfileLibrary library) => store.Write(ProfilesKey, library);

    internal void SwitchProfile(ProfileLibrary library, IslandLayout next)
    {
        var previous = IslandProfiles.Snapshot(prefs);
        IslandProfiles.CopyTo(next, prefs);
        try { store.WriteProfileSwitch(prefs, ProfilesKey, library with { Previous = previous }); }
        catch { IslandProfiles.CopyTo(previous, prefs); throw; }
        sharedHeight = null;
        queue.Clear();
        activeNotice = null;
        expiration.Stop();
        RefreshSettings();
    }
}
