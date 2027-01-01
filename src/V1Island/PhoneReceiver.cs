using Microsoft.Extensions.Hosting;
using System.Net;
using System.Runtime.InteropServices;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace V1Island;

internal sealed partial class IslandWindow
{
    private CancellationTokenSource? receiving;

    private UIElement ReceiveView(bool room)
    {
        var root = Ui.Stack();
        var body = Ui.Stack();
        var status = Ui.Text("Подготовка…", 13, true);
        status.TextWrapping = TextWrapping.Wrap;
        var hint = Ui.Text(room ? "Сканируйте один QR на всех устройствах.\nТолько доверенная сеть · HTTP без шифрования" : "Только доверенная сеть · HTTP без шифрования\nОдин файл · 5 минут на начало передачи", 12, quiet: true);
        hint.TextWrapping = TextWrapping.Wrap;
        hint.Margin = new Thickness(0, 5, 0, 5);
        body.Margin = new Thickness(0, 6, 0, 0);
        var side = Ui.Stack(Ui.Text(room ? "Локальная комната" : "С телефона на ПК", 16, true), hint, status);
        side.VerticalAlignment = VerticalAlignment.Center;
        var code = new Border { Child = Emblem(Glyph.Download), Width = 210, Height = 210, Margin = new Thickness(0, 0, 16, 0) };
        DockPanel.SetDock(code, Dock.Left);
        var card = new DockPanel { Children = { code, side } };
        var transfer = Ui.Card(card);
        side.Children.Add(body);
        root.Children.Add(Ui.Split(Ui.Text(room ? "При выходе временные копии удалятся" : "Не закрывайте панель до конца передачи", 12, quiet: true),
            Ui.Button("Вернуться к файлам", () => Open(Page.Files))));
        CancellationTokenSource? local = null;
        void Cancel() => local?.Cancel();
        root.Unloaded += (_, _) => Cancel();
        root.Loaded += (_, _) =>
        {
            try
            {
                var addresses = FileShareSession.Addresses().OrderByDescending(ip => ip.GetAddressBytes() is [192,168,..]).ToArray();
                if (addresses.Length == 0) { status.Text = "Подключите ПК к локальной сети"; return; }
                if (!room && shelfFiles.Length >= ShelfCapacity) { status.Text = "Освободите место на полке"; return; }
                var address = addresses[0];
                if (addresses.Length > 1)
                    body.Children.Add(Ui.Menu(address.ToString(), addresses.Select(ip =>
                        (ip.ToString(), (Action)(() => Start(ip)))), ""));
                else body.Children.Add(Ui.Text(address.ToString(), 12));
                body.Children.Add(Ui.Button(room ? "Новая комната" : "Новый QR-код", () => Start(address)));
                body.Children.Add(Ui.Button("Остановить", Cancel));
                foreach (FrameworkElement button in body.Children) button.Margin = new Thickness(0, 0, 0, 5);
                Start(address);

                async void Start(IPAddress ip)
                {
                    if (!root.IsLoaded) return;
                    address = ip;
                    receiving?.Cancel();
                    using var session = new CancellationTokenSource();
                    local = receiving = session;
                    code.Child = null;
                    status.Text = "Подготовка…";
                    var events = new Progress<string>(message =>
                    {
                        if (local != session || session.IsCancellationRequested) return;
                        if (message.StartsWith("http://", StringComparison.Ordinal))
                        {
                            code.Child = Qr(message);
                            status.Text = "Сканируйте камерой телефона";
                        }
                        else status.Text = message;
                    });
                    try
                    {
                        if (room)
                        {
                            await Task.Run(() => TransferRoom.Run(ip, events, session.Token));
                            return;
                        }
                        string path = await Task.Run(() => PhoneReceiver.Run(ip, PhoneReceiver.Downloads(), events, session.Token));
                        if (stopping) return;
                        if (shelfFiles.Length < ShelfCapacity)
                        {
                            shelfFiles = [path, .. shelfFiles];
                            store.Write("file-shelf", shelfFiles);
                        }
                        if (local == session && root.IsLoaded && opened && page == Page.Receive)
                        {
                            Open(Page.Files);
                            Feedback("Получено в Загрузки → V1 Island · " + Path.GetFileName(path));
                        }
                    }
                    catch (OperationCanceledException) { if (local == session) status.Text = room ? "Комната закрыта" : "Приём остановлен или время вышло"; }
                    catch (Exception) { if (local == session) status.Text = room ? "Не удалось открыть комнату. Проверьте адрес сети" : "Проверьте адрес сети и доступ к папке загрузок"; }
                    finally
                    {
                        if (receiving == session) receiving = null;
                        if (local == session) { local = null; code.Child = null; }
                    }
                }
            }
            catch { status.Text = "Не удалось получить адрес компьютера"; }
        };
        return PageBody(null, transfer, root);
    }
}

internal static class PhoneReceiver
{
    private const long Reserve = 64L * 1024 * 1024;

    [DllImport("kernel32.dll", EntryPoint = "GetDiskFreeSpaceExW", CharSet = CharSet.Unicode, ExactSpelling = true)]
    internal static extern bool GetFreeSpace(string directory, out long available, nint total, nint free);

    private static string TransferStatus(long received, long length, double seconds)
    {
        double rate = received / seconds;
        double remaining = Math.Ceiling((length - received) / rate);
        string eta = remaining >= 3600 ? $"{Math.Floor(remaining / 3600)} ч {Math.Floor(remaining / 60) % 60} мин"
            : remaining >= 60 ? $"{Math.Floor(remaining / 60)} мин {remaining % 60} с" : $"{remaining} с";
        string speed = rate >= 1048576 ? $"{rate / 1048576:F1} МиБ/с" : $"{rate / 1024:F1} КиБ/с";
        return $"Получено {Math.Floor(100d * received / length)}% · {speed}\nОсталось ≈ {eta}";
    }

    private static readonly byte[] PageBytes = ReadPage();

    internal static byte[] ReadPage(string name = "Phone")
    {
        using var resource = typeof(PhoneReceiver).Assembly.GetManifestResourceStream($"V1Island.{name}.html")!;
        using var data = new MemoryStream();
        resource.CopyTo(data);
        return data.ToArray();
    }

    [DllImport("shell32.dll")]
    private static extern int SHGetKnownFolderPath(in Guid id, uint flags, nint token, out nint path);

    internal static string Downloads()
    {
        Guid downloads = new("374DE290-123F-4565-9164-39C4925E467B");
        Marshal.ThrowExceptionForHR(SHGetKnownFolderPath(downloads, 0, 0, out var path));
        try { return Path.Combine(Marshal.PtrToStringUni(path)!, "V1 Island"); }
        finally { Marshal.FreeCoTaskMem(path); }
    }

    internal static WebApplication Server(IPAddress address, int connections)
    {
        var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { Args = [], ContentRootPath = AppContext.BaseDirectory });
        builder.Logging.ClearProviders();
        builder.WebHost.UseKestrel(options =>
        {
            options.Listen(address, 0);
            options.Limits.MaxConcurrentConnections = connections;
            options.Limits.MaxRequestBodySize = null;
            options.Limits.MaxRequestHeadersTotalSize = 16384;
            options.AddServerHeader = false;
        });
        return builder.Build();
    }

    internal static void Headers(HttpResponse res)
    {
        res.Headers.CacheControl = "no-store";
        res.Headers["Referrer-Policy"] = "no-referrer";
        res.Headers["X-Content-Type-Options"] = "nosniff";
        res.Headers["Content-Security-Policy"] = "default-src 'none'; script-src 'unsafe-inline'; style-src 'unsafe-inline'; connect-src 'self'; frame-ancestors 'none'; base-uri 'none'";
    }

    internal static async Task<string> Run(IPAddress address, string directory, IProgress<string> progress, CancellationToken stop)
    {
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(stop);
        lifetime.CancelAfter(TimeSpan.FromMinutes(5));
        var token = lifetime.Token;
        var done = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        string key = "/" + Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(24));
        await using var app = Server(address, 12);
        int claimed = 0;
        app.Run(async context =>
        {
            var req = context.Request;
            var res = context.Response;
            Headers(res);
            if (req.Path.Value != key || req.Host.Host != address.ToString() || req.Host.Port != context.Connection.LocalPort)
            { res.StatusCode = 404; return; }
            if (HttpMethods.IsGet(req.Method))
            {
                res.ContentType = "text/html; charset=utf-8";
                await res.Body.WriteAsync(PageBytes, token);
                return;
            }
            if (!HttpMethods.IsPost(req.Method) || !req.Headers.TryGetValue("X-Island-Name", out var encoded) ||
                req.ContentLength is not long length || length < 0 ||
                (req.Headers.Origin.Count > 0 && req.Headers.Origin.ToString() != "http://" + req.Host.Value))
            { res.StatusCode = 400; return; }
            if (Interlocked.CompareExchange(ref claimed, 1, 0) != 0) { res.StatusCode = 409; return; }
            string? temp = null;
            bool saved = false;
            try
            {
                lifetime.CancelAfter(Timeout.InfiniteTimeSpan);
                using var upload = CancellationTokenSource.CreateLinkedTokenSource(token, context.RequestAborted);
                string name = SafeName(Uri.UnescapeDataString(encoded.ToString()));
                Directory.CreateDirectory(directory);
                if (!GetFreeSpace(Path.TrimEndingDirectorySeparator(directory) + Path.DirectorySeparatorChar, out long available, 0, 0))
                    throw new IOException("Не удалось проверить свободное место");
                if (length > available - Reserve)
                { res.StatusCode = 507; return; }
                temp = Path.Combine(directory, $".{Guid.NewGuid():N}.part");
                await using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, true))
                {
                    byte[] buffer = new byte[128 * 1024];
                    long total = 0;
                    var clock = System.Diagnostics.Stopwatch.StartNew();
                    long nextUpdate = 500;
                    progress.Report("Приём файла…");
                    while (total < length)
                    {
                        int n = await req.Body.ReadAsync(buffer, upload.Token);
                        if (n == 0) throw new EndOfStreamException();
                        await file.WriteAsync(buffer.AsMemory(0, n), upload.Token);
                        total += n;
                        if (clock.ElapsedMilliseconds >= nextUpdate && total < length)
                        {
                            progress.Report(TransferStatus(total, length, clock.Elapsed.TotalSeconds));
                            nextUpdate = clock.ElapsedMilliseconds + 500;
                        }
                    }
                }
                upload.Token.ThrowIfCancellationRequested();
                File.WriteAllText(temp + ":Zone.Identifier", "[ZoneTransfer]\r\nZoneId=3\r\n");
                string path = Path.Combine(directory, name);
                if (File.Exists(path) || Directory.Exists(path))
                    path = Path.Combine(directory, $"{Guid.NewGuid():N}-{name}");
                File.Move(temp, path);
                saved = true;
                res.StatusCode = 201;
                res.ContentLength = 0;
                try { await res.CompleteAsync(); }
                finally { done.TrySetResult(path); }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or OperationCanceledException)
            {
                if (!res.HasStarted) res.StatusCode = ex.HResult is unchecked((int)0x80070070) or unchecked((int)0x80070027) ? 507 : 500;
            }
            finally
            {
                if (!saved)
                {
                    if (temp != null) try { File.Delete(temp); } catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
                    progress.Report(res.StatusCode == 507 ? "На ПК мало свободного места" : "Передача прервана. Можно повторить");
                    lifetime.CancelAfter(TimeSpan.FromMinutes(5));
                    Interlocked.Exchange(ref claimed, 0);
                }
            }
        });
        await app.StartAsync(token);
        try
        {
            progress.Report(app.Urls.Single().TrimEnd('/') + key);
            return await done.Task.WaitAsync(token);
        }
        finally { await app.StopAsync(TimeSpan.FromSeconds(2)); }
    }

    internal static string SafeName(string raw)
    {
        string name = Path.GetFileName(raw).Trim().TrimEnd('.', ' ');
        foreach (char c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
        name = new string(name.Where(c => char.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.Format).ToArray());
        if (name.Length == 0) name = "file";
        if (name.Length > 150) name = name[..70] + "_" + name[^70..];
        string stem = name.Split('.')[0].TrimEnd().ToUpperInvariant();
        if (stem is "CON" or "NUL" or "PRN" or "AUX" or "CONIN$" or "CONOUT$" ||
            (stem.Length == 4 && (stem.StartsWith("COM") || stem.StartsWith("LPT")) && char.IsNumber(stem[3])))
            name = "_" + name;
        if (Path.GetExtension(name).ToLowerInvariant() is ".lnk" or ".url" or ".scf" or ".ini" or ".library-ms" or ".search-ms")
            name += ".download";
        return name;
    }
}
