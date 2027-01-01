using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Hosting;
using System.Net;
using System.Security.Cryptography;

namespace V1Island;

internal sealed class TransferRoom
{
    private sealed record Device(int Number)
    {
        public long Seen = Environment.TickCount64;
        public bool Online => Environment.TickCount64 - Seen < 20000;
    }

    private sealed record Item(string Id, string Name, long Size, int From, int To, FileStream Storage);
    private static readonly byte[] Html = PhoneReceiver.ReadPage("Room");
    private static string Secret() => Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
    private readonly string path = "/" + Secret();
    private readonly object gate = new();
    private readonly Dictionary<string, Device> devices = new();
    private readonly List<Item> files = new();
    private long reserved;
    private int uploads;

    internal static async Task Run(IPAddress address, IProgress<string> progress, CancellationToken stop)
    {
        var room = new TransferRoom();
        await using var app = PhoneReceiver.Server(address, 64);
        app.Run(async context =>
        {
            var req = context.Request;
            PhoneReceiver.Headers(context.Response);
            if (req.Path.Value != room.path || req.Host.Host != address.ToString() ||
                req.Host.Port != context.Connection.LocalPort ||
                (req.Headers.Origin.Count > 0 && req.Headers.Origin.ToString() != "http://" + req.Host.Value))
            {
                context.Response.StatusCode = 404;
                return;
            }
            using var request = CancellationTokenSource.CreateLinkedTokenSource(stop, context.RequestAborted);
            await room.Handle(context, request.Token);
        });
        await app.StartAsync(stop);
        try
        {
            progress.Report(app.Urls.Single().TrimEnd('/') + room.path);
            string last = "";
            while (true)
            {
                string status;
                lock (room.gate)
                    status = $"В сети · {room.devices.Values.Count(x => x.Online)}     Файлов · {room.files.Count}" +
                        (room.uploads > 0 ? $"     Загрузка · {room.uploads}" : "");
                if (status != last) progress.Report(last = status);
                await Task.Delay(1000, stop);
            }
        }
        finally
        {
            try { await app.StopAsync(TimeSpan.FromSeconds(2)); }
            finally
            {
                lock (room.gate)
                    foreach (var item in room.files) item.Storage.Dispose();
            }
        }
    }

    private async Task Handle(HttpContext context, CancellationToken token)
    {
        var req = context.Request;
        var res = context.Response;
        if (HttpMethods.IsGet(req.Method))
        {
            if (!req.Query.TryGetValue("file", out var id))
            {
                res.ContentType = "text/html; charset=utf-8";
                await res.Body.WriteAsync(Html, token);
                return;
            }
            // Only the intended participants receive this unguessable download URL.
            Item? item;
            lock (gate) item = files.Find(f => f.Id == id.ToString());
            if (item == null) { res.StatusCode = 404; return; }
            await using var input = new FileStream(item.Storage.Name, FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete, 81920, true);
            res.ContentType = "application/octet-stream";
            res.Headers.ContentDisposition = "attachment; filename*=UTF-8''" + Uri.EscapeDataString(item.Name);
            res.ContentLength = item.Size;
            await input.CopyToAsync(res.Body, token);
            return;
        }
        string secret = req.Headers["X-Device"].ToString();
        if (!HttpMethods.IsPost(req.Method) || secret.Length != 48 || !secret.All(char.IsAsciiHexDigit))
        { res.StatusCode = 400; return; }

        int from;
        int to = 0;
        long length = 0;
        object? returnState = null;
        string directory = Path.GetTempPath();
        lock (gate)
        {
            if (!devices.TryGetValue(secret, out var device))
            {
                if (devices.Count >= 64) { res.StatusCode = 429; return; }
                devices.Add(secret, device = new(devices.Count + 1));
            }
            device.Seen = Environment.TickCount64;
            from = device.Number;
            if (req.Query.ContainsKey("state"))
            {
                returnState = new
                {
                    me = from,
                    peers = devices.Values.Where(d => d.Number != from && d.Online).Select(d => d.Number).ToArray(),
                    files = files.Where(f => f.To == 0 || f.To == from || f.From == from)
                        .Select(f => new { f.Id, f.Name, f.Size, f.From, f.To }).ToArray()
                };
            }
            else
            {
                if (!int.TryParse(req.Query["to"], out to) || !req.Headers.ContainsKey("X-Island-Name") ||
                    req.ContentLength is not long size || size < 0)
                { res.StatusCode = 400; return; }
                if (to != 0 && !devices.Values.Any(d => d.Number == to && d.Online && to != from))
                { res.StatusCode = 409; return; }
                if (files.Count + uploads >= 100 || uploads >= 8) { res.StatusCode = 429; return; }
                if (!PhoneReceiver.GetFreeSpace(directory, out long available, 0, 0) ||
                    size > available - reserved - 64L * 1024 * 1024)
                { res.StatusCode = 507; return; }
                reserved += length = size;
                uploads++;
            }
        }
        if (returnState != null)
        {
            await res.WriteAsJsonAsync(returnState, token);
            return;
        }
        FileStream? storage = null;
        try
        {
            string name = PhoneReceiver.SafeName(Uri.UnescapeDataString(req.Headers["X-Island-Name"].ToString()));
            storage = new FileStream(Path.Combine(directory, $"V1Room-{Guid.NewGuid():N}.part"),
                FileMode.CreateNew, FileAccess.Write, FileShare.Read, 81920,
                FileOptions.Asynchronous | FileOptions.DeleteOnClose);
            await req.Body.CopyToAsync(storage, token);
            await storage.FlushAsync(token);
            if (storage.Length != length) throw new EndOfStreamException();
            lock (gate)
            {
                token.ThrowIfCancellationRequested();
                files.Add(new(Secret(), name, length, from, to, storage));
                storage = null;
            }
            res.StatusCode = 201;
        }
        catch (IOException) { res.StatusCode = 500; }
        finally
        {
            lock (gate) { reserved -= length; uploads--; }
            if (storage != null) await storage.DisposeAsync();
        }
    }
}
