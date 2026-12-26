using System.Diagnostics;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace V1Island;

internal sealed record WeatherPlace(int Id, string City, string Area, double Latitude, double Longitude)
{
    internal static WeatherPlace Default { get; } = new(498817, "Санкт-Петербург", "Россия", 59.9386, 30.3141);
    internal string CacheKey => Id == Default.Id ? "weather" : $"weather:{Id}";
    internal string Label => string.IsNullOrEmpty(Area) || Area == City ? City : City + " · " + Area;
}

internal sealed record WeatherSample(double Temperature, double Feels, int Code, DateTimeOffset Saved)
{
    internal string Condition => Code switch
    {
        0 => "Ясно", 1 or 2 => "Переменная облачность", 3 => "Пасмурно", 45 or 48 => "Туман",
        51 or 53 or 55 or 56 or 57 => "Морось", 61 or 63 or 65 or 66 or 67 => "Дождь",
        71 or 73 or 75 or 77 or 85 or 86 => "Снег", 80 or 81 or 82 => "Ливень", >= 95 => "Гроза", _ => "Метеоданные"
    };
    internal string Icon => Code == 0 ? "\uE706" : Glyph.Weather;
}

internal sealed class Extras : IDisposable
{
    private readonly Store store;
    private readonly HttpClient http = new() { Timeout = TimeSpan.FromSeconds(8) };
    private DateTimeOffset lastWeatherAttempt;
    private bool disposed;
    private (ulong Idle, ulong Total, long Rx, long Tx, double Timestamp)? previous;
    internal WeatherSample? Weather { get; private set; }
    internal WeatherPlace Place { get; private set; } = WeatherPlace.Default;
    internal bool WeatherOffline { get; private set; }

    public Extras(Store store)
    {
        this.store = store;
        Weather = store.Read<WeatherSample>("weather");
    }

    internal void SetWeatherPlace(WeatherPlace place)
    {
        if (place == Place) return;
        Place = place;
        Weather = store.Read<WeatherSample>(Place.CacheKey);
        WeatherOffline = false;
        lastWeatherAttempt = default;
    }

    internal async Task<WeatherPlace[]?> FindPlaces(string query)
    {
        try
        {
            string url = "https://geocoding-api.open-meteo.com/v1/search?count=6&language=ru&name=" + Uri.EscapeDataString(query);
            using var json = JsonDocument.Parse(await http.GetStringAsync(url));
            if (!json.RootElement.TryGetProperty("results", out var matches)) return [];
            return matches.EnumerateArray().Select(item => new WeatherPlace(item.GetProperty("id").GetInt32(),
                item.GetProperty("name").GetString() ?? query, item.TryGetProperty("country", out var country) ? country.GetString() ?? "" : "",
                item.GetProperty("latitude").GetDouble(), item.GetProperty("longitude").GetDouble())).DistinctBy(place => place.Id).ToArray();
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or KeyNotFoundException or InvalidOperationException)
        {
            return null;
        }
    }

    internal async Task LoadWeather()
    {
        if (DateTimeOffset.UtcNow - (Weather?.Saved ?? DateTimeOffset.MinValue) < TimeSpan.FromMinutes(15) ||
            DateTimeOffset.UtcNow - lastWeatherAttempt < TimeSpan.FromMinutes(2)) return;
        lastWeatherAttempt = DateTimeOffset.UtcNow;
        var place = Place;
        try
        {
            string url = FormattableString.Invariant($"https://api.open-meteo.com/v1/forecast?latitude={place.Latitude}&longitude={place.Longitude}&current=temperature_2m,apparent_temperature,weather_code&timezone=Europe%2FMoscow");
            using var json = JsonDocument.Parse(await http.GetStringAsync(url));
            if (disposed || place != Place) return;
            var current = json.RootElement.GetProperty("current");
            Weather = new(current.GetProperty("temperature_2m").GetDouble(), current.GetProperty("apparent_temperature").GetDouble(),
                current.GetProperty("weather_code").GetInt32(), DateTimeOffset.UtcNow);
            store.Write(place.CacheKey, Weather);
            WeatherOffline = false;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or KeyNotFoundException or InvalidOperationException)
        {
            if (place == Place) WeatherOffline = true;
        }
    }

    internal int? GpuLoad { get; private set; }

    internal async Task<string> Hardware()
    {
        var lines = new List<string>();
        var memory = new Native.MemoryStatus { Size = (uint)Marshal.SizeOf<Native.MemoryStatus>() };
        if (Native.GlobalMemoryStatusEx(ref memory))
            lines.Add($"RAM   {(memory.Total - memory.Available) / 1073741824d:F1} / {memory.Total / 1073741824d:F1} ГБ");
        if (Native.GetSystemTimes(out var idle, out var kernel, out var user))
        {
            ulong total = kernel.Value + user.Value;
            var nics = NetworkInterface.GetAllNetworkInterfaces().Where(n => n.OperationalStatus == OperationalStatus.Up &&
                n.NetworkInterfaceType is NetworkInterfaceType.Ethernet or NetworkInterfaceType.Wireless80211)
                .Select(n => n.GetIPStatistics()).ToArray();
            long rx = nics.Sum(n => n.BytesReceived), tx = nics.Sum(n => n.BytesSent);
            double now = Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;
            if (previous is { } p && total > p.Total && idle.Value >= p.Idle && now > p.Timestamp)
            {
                lines.Insert(0, $"CPU   {Math.Clamp(100 * (1 - (idle.Value - p.Idle) / (double)(total - p.Total)), 0, 100):F0}%");
                double seconds = now - p.Timestamp;
                if (rx >= p.Rx && tx >= p.Tx && nics.Length > 0) lines.Add($"Сеть   ↓ {(rx - p.Rx) / seconds / 1024:F0}   ↑ {(tx - p.Tx) / seconds / 1024:F0} КБ/с");
            }
            previous = (idle.Value, total, rx, tx, now);
        }
        try
        {
            GpuLoad = null;
            string tool = Path.Combine(Environment.SystemDirectory, "nvidia-smi.exe");
            if (File.Exists(tool))
            {
                using var process = Process.Start(new ProcessStartInfo(tool, "--query-gpu=utilization.gpu,temperature.gpu,memory.used,memory.total --format=csv,noheader,nounits")
                    { RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true });
                if (process != null)
                {
                    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                    var output = await process.StandardOutput.ReadToEndAsync(timeout.Token);
                    await process.WaitForExitAsync(timeout.Token);
                    if (process.ExitCode == 0)
                        foreach (var line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
                        {
                            var fields = line.Split(',', StringSplitOptions.TrimEntries);
                            if (fields.Length != 4) continue;
                            if (int.TryParse(fields[0], out int gpu))
                            {
                                GpuLoad ??= gpu;
                                lines.Add(int.TryParse(fields[1], out int temperature) ? $"GPU   {gpu}%  ·  {temperature} °C" : $"GPU   {gpu}%");
                            }
                            if (int.TryParse(fields[2], out int used) && int.TryParse(fields[3], out int totalMemory))
                                lines.Add($"VRAM   {used} / {totalMemory} МБ");
                        }
                }
            }
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or OperationCanceledException) { }
        return string.Join("\n", lines);
    }

    public void Dispose()
    {
        disposed = true;
        http.Dispose();
    }
}
