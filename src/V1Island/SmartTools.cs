using System.Windows.Media.Animation;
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
    private TextBlock? lyricLine;
    private (string Title, string Artist)? lyricSong;
    private (double Time, string Text)[] lines = [];
    private string lyricStatus = "";
    private int lyricRequest;

    private UIElement LyricsView()
    {
        lyricLine = Ui.Text("", 15, true);
        lyricLine.TextWrapping = TextWrapping.Wrap;
        var search = Ui.Button("Найти в LRCLIB", async () => await LoadLyrics());
        search.ToolTip = "Отправить название трека и исполнителя в LRCLIB";
        return Ui.Card(Ui.Stack(Ui.Split(Ui.Text("Текст песни", 13, true), search), lyricLine), true);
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
        if (lyricLine == null) return;
        if (media.Current is not { } track || lyricSong != (track.Title, track.Artist))
        {
            lyricLine.Text = "Поиск по названию и исполнителю";
            return;
        }
        double time = media.Timeline().Position.TotalSeconds;
        string? text = lines.LastOrDefault(x => x.Time <= time).Text;
        var next = lines.Length == 0 ? lyricStatus : string.IsNullOrEmpty(text) ? "♪" : text;
        if (lyricLine.Text == next) return;
        lyricLine.Text = next;
        if (MotionScale <= 0) return;
        var lift = new TranslateTransform();
        lyricLine.RenderTransform = lift;
        lift.BeginAnimation(TranslateTransform.YProperty,
            new DoubleAnimation(5, 0, TimeSpan.FromMilliseconds(220 * MotionScale))
            { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }, FillBehavior = FillBehavior.Stop });
    }
}
