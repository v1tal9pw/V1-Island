using System.IO.Compression;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Windows.Media.Imaging;

namespace V1Island;

internal sealed partial class IslandWindow
{
    private FileShareSession? share;
    private static bool IsShelfImage(string path) => Path.GetExtension(path).ToLowerInvariant() is
        ".png" or ".jpg" or ".jpeg" or ".bmp" or ".tiff" or ".tif" or ".gif";

    private FrameworkElement FileActions(string path)
    {
        var panel = Ui.Stack();
        var actions = Ui.Row().WithMargin(new Thickness(0, 7, 0, 0));
        if (IsShelfImage(path))
            foreach (string format in new[] { "PNG", "JPG", "BMP" })
                actions.Children.Add(Ui.Button(format, async () => await ConvertFile(path, format)));
        actions.Children.Add(Ui.Button("ZIP", async () => await ConvertFile(path, "ZIP")));
        actions.Children.Add(Ui.Button("На телефон", () =>
        {
            if (panel.Children.Count > 1) panel.Children.RemoveAt(1);
            var choices = Ui.Stack(Ui.Text("HTTP · только для доверенной сети", 12, true),
                Ui.Text("Выберите адрес ПК в сети телефона", 12, quiet: true));
            panel.Children.Add(choices);
            try
            {
                foreach (var ip in FileShareSession.Addresses())
                    choices.Children.Add(Ui.Button(ip.ToString(), async () =>
                    {
                        share?.Dispose();
                        try
                        {
                            using var session = new FileShareSession(ip);
                            share = session;
                            choices.Children.Clear();
                            choices.Children.Add(Qr(session.Url));
                            var label = Ui.Text("До 5 минут · не закрывайте полку", 12);
                            choices.Children.Add(label);
                            choices.Children.Add(Ui.Button("Остановить", session.Dispose));
                            void Close(object sender, RoutedEventArgs e) => session.Dispose();
                            panel.Unloaded += Close;
                            try { await session.Send(path); label.Text = "Файл отправлен"; }
                            catch { label.Text = "Передача завершена или прервана"; }
                            finally
                            {
                                panel.Unloaded -= Close;
                                choices.Children.Clear();
                                choices.Children.Add(label);
                            }
                        }
                        catch { Feedback("Не удалось открыть локальный адрес"); }
                    }));
                if (choices.Children.Count == 2) choices.Children.Add(Ui.Text("Нет адреса локальной сети"));
            }
            catch { Feedback("Сеть недоступна"); }
        }));
        panel.Children.Add(actions);
        return panel;
    }

    private async Task ConvertFile(string path, string format)
    {
        try
        {
            var result = await Task.Run(() => ExportCopy(path, format));
            if (shelfFiles.Length < ShelfCapacity)
            {
                shelfFiles = [result, .. shelfFiles];
                store.Write("file-shelf", shelfFiles);
                if (opened && page == Page.Files) Render(animate: false);
            }
            Feedback("Создано рядом с исходником · " + Path.GetFileName(result));
        }
        catch { Feedback("Проверьте формат файла и доступ к папке"); }
    }

    internal static string ExportCopy(string path, string format)
    {
        string target = Path.ChangeExtension(path, null) + $"_{Guid.NewGuid():N}"[..9] + "." + format.ToLowerInvariant();
        using var source = File.OpenRead(path);
        var output = new FileStream(target, FileMode.CreateNew, FileAccess.Write);
        try
        {
            using (output)
            {
                if (format == "ZIP")
                {
                    using var zip = new ZipArchive(output, ZipArchiveMode.Create);
                    using var entry = zip.CreateEntry(Path.GetFileName(path)).Open();
                    source.CopyTo(entry);
                }
                else
                {
                    BitmapEncoder encoder = format switch
                    {
                        "PNG" => new PngBitmapEncoder(),
                        "JPG" => new JpegBitmapEncoder { QualityLevel = 90 },
                        _ => new BmpBitmapEncoder()
                    };
                    var frame = BitmapFrame.Create(source, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
                    if ((long)frame.PixelWidth * frame.PixelHeight > 50000000) throw new InvalidDataException();
                    encoder.Frames.Add(frame);
                    encoder.Save(output);
                }
            }
            return target;
        }
        catch { File.Delete(target); throw; }
    }
}

internal sealed class FileShareSession : IDisposable
{
    private readonly TcpListener server;
    private readonly CancellationTokenSource timeout = new(TimeSpan.FromMinutes(5));
    private readonly string key = "/" + Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(24));
    internal string Url { get; }
    private bool closed;

    internal static IEnumerable<IPAddress> Addresses() => NetworkInterface.GetAllNetworkInterfaces()
        .Where(n => n.OperationalStatus == OperationalStatus.Up)
        .OrderByDescending(n => n.GetIPProperties().GatewayAddresses.Count > 0)
        .ThenByDescending(n => n.NetworkInterfaceType == NetworkInterfaceType.Wireless80211)
        .ThenByDescending(n => n.GetPhysicalAddress().GetAddressBytes().Length == 6)
        .SelectMany(n => n.GetIPProperties().UnicastAddresses).Select(a => a.Address)
        .Where(a => a.AddressFamily == AddressFamily.InterNetwork &&
            a.GetAddressBytes() is [10, ..] or [192, 168, ..] or [172, >= 16 and <= 31, ..]).Distinct();

    internal FileShareSession(IPAddress ip)
    {
        server = new(ip, 0);
        server.Start(4);
        Url = $"http://{server.LocalEndpoint}{key}";
    }

    internal async Task Send(string path)
    {
        var token = timeout.Token;
        while (true)
        {
            using var client = await server.AcceptTcpClientAsync(token).ConfigureAwait(false);
            using var stream = client.GetStream();
            using var read = CancellationTokenSource.CreateLinkedTokenSource(token);
            read.CancelAfter(3000);
            var buffer = new byte[8192];
            int count = 0;
            try
            {
                while (count < buffer.Length)
                {
                    int n = await stream.ReadAsync(buffer.AsMemory(count), read.Token);
                    if (n == 0) break;
                    count += n;
                    if (buffer.AsSpan(0, count).IndexOf("\r\n\r\n"u8) >= 0) break;
                }
            }
            catch (Exception ex) when (ex is IOException or OperationCanceledException) { continue; }
            if (!Encoding.ASCII.GetString(buffer, 0, count).StartsWith($"GET {key} HTTP/1.", StringComparison.Ordinal)) continue;
            using var file = File.OpenRead(path);
            string headers = $"HTTP/1.1 200 OK\r\nContent-Type: application/octet-stream\r\nContent-Disposition: attachment; filename*=UTF-8''{Uri.EscapeDataString(Path.GetFileName(path))}\r\nContent-Length: {file.Length}\r\nCache-Control: no-store\r\nConnection: close\r\n\r\n";
            await stream.WriteAsync(Encoding.ASCII.GetBytes(headers), token);
            await file.CopyToAsync(stream, token);
            return;
        }
    }

    public void Dispose()
    {
        if (closed) return;
        closed = true;
        timeout.Cancel();
        server.Stop();
        timeout.Dispose();
    }
}
