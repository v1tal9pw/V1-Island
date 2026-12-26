using System.Globalization;
using System.Text.RegularExpressions;
using System.Windows.Automation;
using System.Windows.Media.Imaging;
using Windows.ApplicationModel.DataTransfer;
using WinClip = Windows.ApplicationModel.DataTransfer.Clipboard;
using Imaging = Windows.Graphics.Imaging;

namespace V1Island;

internal sealed partial class IslandWindow
{
    private FrameworkElement BufferView()
    {
        var host = new Border();
        var rows = new List<FrameworkElement>();
        var caption = Ui.Text("Буфер обмена", 16, true);
        var number = Ui.Text("", 12, true);
        int pageIndex = 0;
        var back = Ui.Button("Предыдущая страница", () => { }, Glyph.Previous);
        var next = Ui.Button("Следующая страница", () => { }, Glyph.Next);
        var pager = Ui.Row(back, number, next);
        pager.Visibility = Visibility.Collapsed;
        var refresh = Ui.Button("Обновить", () => Open(Page.Buffer));
        var heading = Ui.Split(caption, Ui.Row(pager, refresh));
        var list = new System.Windows.Controls.Primitives.UniformGrid { Rows = 1 };
        var search = new TextBox { MaxLength = 100 };
        var filter = Ui.Hint(search,"Поиск в буфере");
        var clear = Ui.Button("Очистить журнал",() =>
        {
            if (MessageBox.Show(this,"Очистить историю буфера обмена Windows?",Native.Title,MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
            try { if (WinClip.ClearHistory()) Open(Page.Buffer); else Feedback("Очистка недоступна"); }
            catch { Feedback("Очистка недоступна"); }
        });
        var view = PageBody(Ui.Stack(heading.WithMargin(new Thickness(0, 0, 0, 5)), Ui.InputRow(filter,clear)), list);
        list.Margin = new Thickness(0,9,0,0);

        host.Child = view;
        var status = Ui.Text("Загрузка…", 13, quiet: true);
        list.Children.Add(status);
        search.TextChanged += (_,_) => ShowPage(0);
        back.Click += (_, _) => ShowPage(pageIndex - 1);
        next.Click += (_, _) => ShowPage(pageIndex + 1);

        void ShowPage(int index)
        {
            var found = rows.Where(r => (r.Tag as string ?? "Изображение").Contains(search.Text,StringComparison.CurrentCultureIgnoreCase)).ToList();
            int pages = Math.Max(1, (found.Count + 2) / 3);
            pageIndex = Math.Clamp(index, 0, pages - 1);
            back.IsEnabled = pageIndex > 0;
            next.IsEnabled = pageIndex + 1 < pages;
            number.Text = $"{pageIndex + 1} / {pages}";
            pager.Visibility = pages > 1 ? Visibility.Visible : Visibility.Collapsed;
            list.Children.Clear();
            if (rows.Count == 0) list.Children.Add(EmptyPage("\uE77F", status.Text, "Скопируйте текст или изображение и обновите список."));
            if (found.Count == 0 && rows.Count > 0) list.Children.Add(EmptyPage("\uE721","Нет совпадений","Попробуйте изменить запрос."));
            foreach (var row in found.Skip(pageIndex * 3).Take(3)) list.Children.Add(row);
        }

        void Preview(string title, Image image)
        {
            image.MaxHeight = 246;
            var close = Ui.Button("К списку", () => host.Child = view);
            host.Child = Ui.Stack(Ui.Split(Ui.Text(title, 15, true), close)
                .WithMargin(new Thickness(0, 0, 0, 8)), Ui.Card(image, true));
        }

        bool started = false;
        host.Loaded += async (_, _) =>
        {
            if (started) return;
            started = true;
            status.Text = "Буфер пуст";
            var values = new HashSet<string>();
            async Task Add(DataPackageView data, ClipboardHistoryItem? item, bool skipBitmap = false)
            {
                if (data.Contains("ExcludeClipboardContentFromMonitorProcessing")) return;
                string stamp = item == null ? "Сейчас" : item.Timestamp.ToLocalTime().ToString("dd.MM  HH:mm:ss");
                if (!skipBitmap && data.Contains(StandardDataFormats.Bitmap))
                {
                    rows.Add(ClipboardImage(data, item, stamp, Preview));
                }
                else if (data.Contains(StandardDataFormats.Text))
                {
                    string value = await data.GetTextAsync();
                    if (!string.IsNullOrWhiteSpace(value) && values.Add(value))
                    {
                        var card = ClipboardText(value, stamp, Preview);
                        card.Tag = value;
                        rows.Add(card);
                    }
                }
            }

            ClipboardHistoryItemsResult? history = null;
            try { history = await WinClip.GetHistoryItemsAsync(); }
            catch { status.Text = "История недоступна. Попробуйте обновить список."; }
            if (!host.IsLoaded) return;
            bool available = history?.Status == ClipboardHistoryItemsResultStatus.Success;
            if (history != null && !available) status.Text = "Включите журнал буфера обмена через Win + V";
            try
            {
                var current = WinClip.GetContent();
                bool firstImage = available && history!.Items.FirstOrDefault()?.Content.Contains(StandardDataFormats.Bitmap) == true;
                await Add(current, null, firstImage);
            }
            catch { status.Text = "Буфер занят. Попробуйте обновить список."; }
            if (available)
            {
                foreach (var item in history!.Items.Take(15))
                {
                    if (!host.IsLoaded) return;
                    try { await Add(item.Content, item); }
                    catch { /* Windows may remove an entry during refresh. */ }
                }
            }
            if (host.IsLoaded) ShowPage(0);
        };
        return host;
    }

    private static Border ClipboardCard(FrameworkElement left, StackPanel body, Action copy)
    {
        left.Margin = new Thickness(0, 2, 0, 12);
        left.HorizontalAlignment = HorizontalAlignment.Center;
        var action = Ui.Button("Копировать", copy);
        action.Margin = new Thickness(0, 10, 0, 0);
        foreach (var line in body.Children.OfType<TextBlock>())
            line.TextTrimming = TextTrimming.CharacterEllipsis;
        var card = Ui.Card(PageBody(left, body, action), true);
        card.Margin = new Thickness(3);
        return card;
    }

    private FrameworkElement ClipboardImage(DataPackageView data, ClipboardHistoryItem? item, string stamp,
        Action<string, Image> preview)
    {
        BitmapSource? source = null;
        var info = Ui.Text("Изображение", 14, true);
        var details = Ui.Text(stamp, 12, quiet: true);
        var thumbnail = Ui.Button("Увеличить изображение", () =>
        {
            if (source != null) preview(info.Text, new Image { Source = source, Stretch = Stretch.Uniform });
        });
        thumbnail.Width = 98;
        thumbnail.Height = 58;
        thumbnail.Padding = new Thickness(2);
        thumbnail.Content = Ui.Icon(Glyph.Camera, 20, Ui.Muted);
        thumbnail.Background = Ui.Solid(105, 5, 11, 21);
        thumbnail.IsEnabled = false;
        bool started = false;
        thumbnail.Loaded += async (_, _) =>
        {
            if (started) return;
            started = true;
            try
            {
                var reference = await data.GetBitmapAsync();
                using var stream = await reference.OpenReadAsync();
                var decoder = await Imaging.BitmapDecoder.CreateAsync(stream);
                uint w = decoder.PixelWidth, h = decoder.PixelHeight;
                double ratio = Math.Min(1, Math.Min(1000d / w, 500d / h));
                var transform = new Imaging.BitmapTransform
                {
                    ScaledWidth = Math.Max(1, (uint)Math.Round(w * ratio)),
                    ScaledHeight = Math.Max(1, (uint)Math.Round(h * ratio))
                };
                var pixels = await decoder.GetPixelDataAsync(Imaging.BitmapPixelFormat.Bgra8,
                    Imaging.BitmapAlphaMode.Straight, transform, Imaging.ExifOrientationMode.IgnoreExifOrientation,
                    Imaging.ColorManagementMode.DoNotColorManage);
                int width = (int)transform.ScaledWidth;
                source = BitmapSource.Create(width, (int)transform.ScaledHeight, 96, 96,
                    PixelFormats.Bgra32, null, pixels.DetachPixelData(), width * 4);
                source.Freeze();
                var image = new Image { Source = source, Stretch = Stretch.Uniform };
                RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
                AutomationProperties.SetName(image, "Миниатюра изображения");
                thumbnail.Content = image;
                thumbnail.IsEnabled = true;
                info.Text = $"Изображение  ·  {w} × {h}";
            }
            catch { info.Text = "Предпросмотр недоступен"; }
        };
        return ClipboardCard(thumbnail, Ui.Stack(info, details.WithMargin(new Thickness(0, 4, 0, 0))), async () =>
        {
            try
            {
                if (item != null)
                {
                    var result = WinClip.SetHistoryItemAsContent(item);
                    Feedback(result == SetHistoryItemAsContentStatus.Success ? "Изображение скопировано" : "Обновите список и повторите");
                }
                else
                {
                    var package = new DataPackage();
                    package.SetBitmap(await data.GetBitmapAsync());
                    WinClip.SetContent(package);
                    Feedback("Изображение скопировано");
                }
            }
            catch { Feedback("Изображение недоступно. Обновите список."); }
        });
    }

    private FrameworkElement ClipboardText(string value, string stamp, Action<string, Image> preview)
    {
        string text = value.Trim();
        var tile = Ui.Tile(Glyph.Note, size: 44);
        var actions = Ui.Row();
        var label = Ui.Text("Текст  ·  " + stamp, 11, quiet: true);
        var sample = Ui.Text(text[..Math.Min(500, text.Length)].ReplaceLineEndings(" "), 13, true);
        sample.TextTrimming = TextTrimming.CharacterEllipsis;
        if (text.Length < 1400 && System.Text.Encoding.UTF8.GetByteCount(text) < 1400 &&
            Uri.TryCreate(text, UriKind.Absolute, out var link) && link.Scheme is "http" or "https")
        {
            label.Text = "Ссылка  ·  " + stamp;
            tile.Child = Ui.Icon("\uE71B", 20, Ui.Accent);
            actions.Children.Add(Ui.Button("В избранное", () => AddFavorite(text, true)));
            actions.Children.Add(Ui.Button("QR ссылки", () => preview("QR ссылки", Qr(text))));
        }
        else if (Regex.IsMatch(text, "^#?[a-fA-F0-9]{6}$"))
        {
            var color = (Color)ColorConverter.ConvertFromString("#" + text.TrimStart('#'));
            label.Text = "Цвет  ·  " + stamp;
            tile.Child = null;
            tile.Background = new SolidColorBrush(color);
            var rgb = $"rgb({color.R}, {color.G}, {color.B})";
            actions.Children.Add(Ui.Button(rgb, () => CopyText(rgb)));
        }
        else if (text.Length <= 80 && Regex.IsMatch(text, @"^[0-9., +*/()-]+$") && text.IndexOfAny(['+', '-', '*', '/']) >= 0)
        {
            try
            {
                using var table = new System.Data.DataTable { Locale = CultureInfo.InvariantCulture };
                var result = table.Compute(text.Replace(',', '.'), "").ToString();
                if (!string.IsNullOrEmpty(result)) actions.Children.Add(Ui.Button("= " + result, () => CopyText(result)));
            }
            catch (Exception) { /* Incomplete expression */ }
        }
        if (actions.Children.Count == 0)
        {
            sample.TextWrapping = TextWrapping.Wrap;
            sample.MaxHeight = 84;
        }
        else actions.Margin = new Thickness(0, 3, 0, 0);
        return ClipboardCard(tile, Ui.Stack(label, sample, actions), () => CopyText(value));
    }
}
