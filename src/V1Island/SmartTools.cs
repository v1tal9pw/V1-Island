using System.Windows.Media.Animation;
using System.Globalization;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows.Media.Imaging;
using WinClip = Windows.ApplicationModel.DataTransfer.Clipboard;
using Windows.ApplicationModel.DataTransfer;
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

    private FrameworkElement BufferView()
    {
        var list = Ui.Stack();
        var view = Ui.Stack(Ui.Split(Ui.Text("Буфер обмена", 16, true),
            Ui.Button("Обновить", () => Open(Page.Buffer))), list);
        view.Loaded += async (_, _) =>
        {
            if (list.Children.Count > 0) return;
            try
            {
                var values = new HashSet<string>();
                void Add(string value)
                {
                    if (string.IsNullOrWhiteSpace(value) || !values.Add(value)) return;
                    var text = value.Trim();
                    var actions = Ui.Row(Ui.Button("Копировать", () => CopyText(value)));
                    var card = Ui.Stack(Ui.Text(text.ReplaceLineEndings(" ")), actions);
                    if (System.Text.Encoding.UTF8.GetByteCount(text) < 1400 && Uri.TryCreate(text, UriKind.Absolute, out var link) && link.Scheme is "http" or "https")
                    {
                        actions.Children.Add(Ui.Button("В избранное", () => AddFavorite(text, true)));
                        actions.Children.Add(Ui.Button("QR ссылки", () =>
                        {
                            if (card.Children.Count == 2) card.Children.Add(Qr(text));
                            else card.Children.RemoveAt(2);
                        }));
                    }
                    if (Regex.IsMatch(text, "^#?[a-fA-F0-9]{6}$"))
                    {
                        var color = (Color)ColorConverter.ConvertFromString("#" + text.TrimStart('#'));
                        actions.Children.Add(new Border { Background = new SolidColorBrush(color), Width = 28, Height = 24, CornerRadius = new(6) });
                        var rgb = $"rgb({color.R}, {color.G}, {color.B})";
                        actions.Children.Add(Ui.Button(rgb, () => CopyText(rgb)));
                    }
                    if (text.Length <= 80 && Regex.IsMatch(text, @"^[0-9., +*/()-]+$") && text.IndexOfAny(['+', '-', '*', '/']) >= 0)
                    {
                        try
                        {
                            using var table = new System.Data.DataTable { Locale = CultureInfo.InvariantCulture };
                            var result = table.Compute(text.Replace(',', '.'), "").ToString();
                            if (!string.IsNullOrEmpty(result)) actions.Children.Add(Ui.Button("= " + result, () => CopyText(result)));
                        }
                        catch (Exception) { /* Incomplete expression */ }
                    }
                    list.Children.Add(Ui.Card(card, true));
                }
                Add(System.Windows.Clipboard.GetText());
                var history = await WinClip.GetHistoryItemsAsync();
                if (history.Status != ClipboardHistoryItemsResultStatus.Success)
                    list.Children.Add(Ui.Text("Для истории включите Win + V", 12, quiet: true));
                foreach (var item in history.Items.Take(15))
                {
                    if (!view.IsLoaded) return;
                    if (item.Content.Contains(StandardDataFormats.Text)) Add(await item.Content.GetTextAsync());
                    else if (item.Content.Contains(StandardDataFormats.Bitmap))
                        list.Children.Add(Ui.Button("Вернуть изображение в буфер", () =>
                        {
                            try { Feedback(WinClip.SetHistoryItemAsContent(item).ToString()); }
                            catch { Feedback("Изображение недоступно"); }
                        }));
                }
                if (list.Children.Count == 0) list.Children.Add(Ui.Text("Буфер пуст"));
            }
            catch { if (view.IsLoaded) Feedback("Не удалось прочитать буфер. Обновите список."); }
        };
        return view;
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
