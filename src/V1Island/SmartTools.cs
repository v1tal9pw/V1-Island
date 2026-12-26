using System.Globalization;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows.Media.Imaging;
using QRCoder;

namespace V1Island;

internal sealed partial class IslandWindow
{
    private static Image Qr(string value)
    {
        using var data = QRCodeGenerator.GenerateQrCode(value, QRCodeGenerator.ECCLevel.M);
        using var code = new PngByteQRCode(data);
        using var stream = new MemoryStream(code.GetGraphic(8));
        var image = BitmapFrame.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        return new Image { Source = image, Width = 196, Height = 196 };
    }

    private void CopyText(string value)
    {
        try { System.Windows.Clipboard.SetText(value); Feedback("Скопировано"); }
        catch { Feedback("Буфер занят"); }
    }

    private static readonly HttpClient lyricsClient = new() { Timeout = TimeSpan.FromSeconds(9), MaxResponseContentBufferSize = 2_000_000 };
    private LyricsPanel? lyrics;
    private (string Title, string Artist)? lyricSong;
    private (double Time, string Text)[] lines = [];
    private string lyricStatus = "";
    private int lyricRequest;

    private UIElement PlayerView()
    {
        var player = MediaCard(true);
        var panel = lyrics = new LyricsPanel(MotionScale);
        var search = Ui.Button("Найти в LRCLIB", async () => await LoadLyrics());
        search.ToolTip = "Отправить название трека и исполнителя в LRCLIB";
        var expand = Ui.Button("Развернуть текст", () => { }, "\uE740");
        var heading = Ui.Split(Ui.Text("Текст песни", 14, true), Ui.Row(search, expand));
        var card = Ui.Card(PageBody(heading, panel));
        var columns = Columns(player, card, .48);
        expand.Click += (_, _) =>
        {
            bool wide = player.Visibility == Visibility.Visible;
            player.Visibility = wide ? Visibility.Collapsed : Visibility.Visible;
            Grid.SetColumn(card, wide ? 0 : 2);
            Grid.SetColumnSpan(card, wide ? 3 : 1);
            expand.Content = Ui.Icon(wide ? "\uE73F" : "\uE740");
            expand.ToolTip = wide ? "Вернуться к плееру" : "Развернуть текст";
            System.Windows.Automation.AutomationProperties.SetName(expand, (string)expand.ToolTip);
        };
        var tick = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(90) };
        tick.Tick += (_, _) =>
        {
            if (panel != lyrics || !opened || stopping) { tick.Stop(); return; }
            if (lines.Length > 0 && media.Current?.Playing == true) UpdateLyrics();
        };
        panel.Loaded += (_, _) => { if (panel == lyrics) tick.Start(); };
        panel.Unloaded += (_, _) => tick.Stop();
        return PageBody(null, columns, VolumeView(false, true));
    }

    internal static (double Time, string Text)[] ParseLyrics(string lrc) =>
        Regex.Matches(lrc, @"\[(\d{1,3}):(\d{2}(?:\.\d+)?)\]([^\r\n]*)")
            .Select(m => (Time: int.Parse(m.Groups[1].Value) * 60 + double.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture),
                Text: m.Groups[3].Value.Trim())).OrderBy(x => x.Time).ToArray();

    private async Task LoadLyrics()
    {
        if (media.Current is not { } track) return;
        int request = ++lyricRequest;
        lyricSong = (track.Title, track.Artist);
        lines = [];
        lyricStatus = "Ищу текст…";
        UpdateLyrics();
        try
        {
            string url = $"https://lrclib.net/api/search?track_name={Uri.EscapeDataString(track.Title)}&artist_name={Uri.EscapeDataString(track.Artist)}";
            using var query = new HttpRequestMessage(HttpMethod.Get, url);
            query.Headers.UserAgent.ParseAdd("V1Island/1.0");
            using var response = await lyricsClient.SendAsync(query);
            using var doc = JsonDocument.Parse(await response.EnsureSuccessStatusCode().Content.ReadAsStringAsync());
            if (request != lyricRequest) return;
            double seconds = media.Timeline().Duration.TotalSeconds;
            var match = doc.RootElement.EnumerateArray().Where(x => x.GetProperty("syncedLyrics").ValueKind == JsonValueKind.String)
                .OrderBy(x => Math.Abs(x.GetProperty("duration").GetDouble() - seconds)).FirstOrDefault();
            if (match.ValueKind != JsonValueKind.Undefined) lines = ParseLyrics(match.GetProperty("syncedLyrics").GetString()!);
            lyricStatus = "Синхронный текст не найден";
        }
        catch { if (request == lyricRequest) lyricStatus = "Не удалось загрузить текст"; }
        UpdateLyrics();
    }

    private void UpdateLyrics()
    {
        if (lyrics == null) return;
        var track = media.Current;
        if (track == null || lyricSong != (track.Title, track.Artist))
        {
            lyrics.Message(track == null ? "Запустите музыку" : "Поиск по названию и исполнителю");
            return;
        }
        if (lines.Length == 0) { lyrics.Message(lyricStatus); return; }
        var (position, duration, _) = media.Timeline();
        lyrics.Show(lines, position.TotalSeconds, duration.TotalSeconds, track.Accent);
    }
}
