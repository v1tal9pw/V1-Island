using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace V1Island;

internal sealed partial class IslandWindow
{
    private FrameworkElement StudioView()
    {
        var password = new PasswordBox { MaxLength = 256, Margin = new Thickness(0, 6, 0, 10) };
        var status = Ui.Text("OBS WebSocket 5 · localhost:4455", 13);
        System.Windows.Automation.AutomationProperties.SetName(password, "Пароль OBS WebSocket");
        status.Margin = new Thickness(0, 4, 0, 14);
        status.TextWrapping = TextWrapping.Wrap;
        var record = Ui.Text();
        var stream = Ui.Text();
        var actions = Ui.Row();
        var scenes = Ui.Row();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        StudioClient? client = null;
        bool busy = false;
        var connect = Ui.Button("Подключить", () => { });
        Ui.Primary(connect);
        connect.MinHeight = 36;
        actions.Margin = new Thickness(0, 8, 0, 0);
        var root = Ui.Card(Ui.Stack(Ui.Text("OBS Studio", 17, true), status,
            Ui.Text("Пароль WebSocket · не сохраняется", 12, quiet: true), password, connect,
            record, stream, actions, scenes));
        root.VerticalAlignment = VerticalAlignment.Center;
        void Disconnect()
        {
            timer.Stop();
            client?.Dispose();
            client = null;
            connect.Content = "Подключить";
            status.Text = "OBS WebSocket 5 · localhost:4455";
            record.Text = stream.Text = "";
            actions.Children.Clear();
            scenes.Children.Clear();
        }
        async Task Refresh(string? command = null, object? data = null)
        {
            if (busy) return;
            busy = true;
            actions.IsEnabled = scenes.IsEnabled = connect.IsEnabled = false;
            try
            {
                if (client == null)
                {
                    status.Text = "Подключение…";
                    client = new StudioClient();
                    await client.Connect(password.Password);
                    password.Clear();
                    connect.Content = "Отключить";
                }
                if (command != null) await client.Request(command, data);
                var rec = await client.Request("GetRecordStatus");
                var liveStatus = await client.Request("GetStreamStatus");
                static string Describe(JsonElement s) => s.GetProperty("outputActive").GetBoolean()
                    ? s.GetProperty("outputTimecode").GetString() ?? "Активно" : "выкл.";
                record.Text = "Запись · " + Describe(rec);
                stream.Text = "Эфир · " + Describe(liveStatus);
                bool recording = rec.GetProperty("outputActive").GetBoolean();
                bool paused = rec.GetProperty("outputPaused").GetBoolean();
                actions.Children.Clear();
                actions.Children.Add(Ui.Button(recording ? "Остановить запись" : "Начать запись",
                    async () => await Refresh(recording ? "StopRecord" : "StartRecord")));
                if (recording) actions.Children.Add(Ui.Button(paused ? "Продолжить" : "Пауза",
                    async () => await Refresh(paused ? "ResumeRecord" : "PauseRecord")));
                var list = await client.Request("GetSceneList");
                status.Text = "Сцена · " + list.GetProperty("currentProgramSceneName").GetString();
                scenes.Children.Clear();
                foreach (var scene in list.GetProperty("scenes").EnumerateArray())
                {
                    string? sceneName = scene.GetProperty("sceneName").GetString();
                    scenes.Children.Add(Ui.Button(sceneName!, async () => await Refresh("SetCurrentProgramScene", new { sceneName })));
                }
                timer.Start();
            }
            catch
            {
                Disconnect();
                status.Text = "Проверьте OBS, пароль и доступность команды";
            }
            finally { busy = false; actions.IsEnabled = scenes.IsEnabled = connect.IsEnabled = true; }
        }
        connect.Click += async (_, _) => { if (client == null) await Refresh(); else Disconnect(); };
        timer.Tick += async (_, _) => await Refresh();
        root.Unloaded += (_, _) => { Disconnect(); password.Clear(); };
        return Columns(Emblem(Glyph.Monitor), root, .29);
    }
}

internal sealed class StudioClient : IDisposable
{
    private readonly ClientWebSocket socket = new();
    private async Task<JsonElement> Receive(CancellationToken token)
    {
        var buffer = new byte[262144];
        int offset = 0;
        while (offset < buffer.Length)
        {
            var part = await socket.ReceiveAsync(buffer.AsMemory(offset), token);
            if (part.MessageType != WebSocketMessageType.Text) throw new InvalidDataException();
            offset += part.Count;
            if (part.EndOfMessage)
                return JsonSerializer.Deserialize<JsonElement>(buffer.AsSpan(0, offset)).GetProperty("d");
        }
        throw new InvalidDataException();
    }

    private Task Send(object value, CancellationToken token) =>
        socket.SendAsync(new ArraySegment<byte>(JsonSerializer.SerializeToUtf8Bytes(value)), WebSocketMessageType.Text, true, token);

    internal async Task Connect(string password)
    {
        using var limit = new CancellationTokenSource(4000);
        await socket.ConnectAsync(new Uri("ws://127.0.0.1:4455"), limit.Token);
        var hello = await Receive(limit.Token);
        var d = new Dictionary<string, object> { ["rpcVersion"] = 1, ["eventSubscriptions"] = 0 };
        if (hello.TryGetProperty("authentication", out var auth))
        {
            static string Hash(string s) => Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(s)));
            d["authentication"] = Hash(Hash(password + auth.GetProperty("salt").GetString()) + auth.GetProperty("challenge").GetString());
        }
        await Send(new { op = 1, d }, limit.Token);
        await Receive(limit.Token);
    }

    internal async Task<JsonElement> Request(string requestType, object? requestData = null)
    {
        using var limit = new CancellationTokenSource(3500);
        var requestId = Guid.NewGuid().ToString();
        await Send(new { op = 6, d = new { requestType, requestId, requestData = requestData ?? new { } } }, limit.Token);
        var result = await Receive(limit.Token);
        if (result.GetProperty("requestId").GetString() != requestId ||
            !result.GetProperty("requestStatus").GetProperty("result").GetBoolean()) throw new InvalidDataException();
        return result.TryGetProperty("responseData", out var value) ? value : default;
    }

    public void Dispose() => socket.Dispose();
}
