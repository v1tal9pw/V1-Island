using System.Net;
using System.Net.Http;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Data.Sqlite;

namespace V1Island;

internal sealed class UpdateCheck : ObservableObject, IDisposable
{
    internal const string Releases = "https://github.com/v1tal9pw/V1-Island/releases";
    private const string Key = "update-check";
    private static readonly TimeSpan Interval = TimeSpan.FromHours(4);
    private static readonly Version Installed = typeof(App).Assembly.GetName().Version!;
    private sealed record Cache(DateTimeOffset Attempt, string? Latest, bool Success);
    private readonly Store store;
    private readonly HttpClient client;
    private readonly DispatcherTimer timer = new(DispatcherPriority.Background);
    private Cache cache;
    private bool busy, stopped;

    internal UpdateCheck(Store store, HttpMessageHandler? handler = null)
    {
        this.store = store;
        client = new HttpClient(handler ?? new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
            { Timeout = TimeSpan.FromSeconds(10) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("V1Island/" + Installed.ToString(3));
        cache = new(default, null, false);
        try { cache = store.Read<Cache>(Key) ?? cache; }
        catch (Exception ex) when (ex is SqliteException or System.Text.Json.JsonException) { }
        timer.Tick += async (_, _) => await CheckIfDue();
    }

    private static Version? Parse(string? value) =>
        Version.TryParse(value, out var version) && version.Build >= 0 && version.Revision == -1
            && version.ToString() == value ? version : null;

    public Visibility Indicator => Parse(cache.Latest) > Installed ? Visibility.Visible : Visibility.Collapsed;
    public string Caption => $"Доступна V1 Island {cache.Latest}";
    public string Status => Indicator == Visibility.Visible ? Caption :
        cache.Attempt == default ? "Проверка обновлений при запуске" :
        cache.Success ? "Новых версий нет" : "Обновления пока не удалось проверить";

    internal void Start()
    {
        if (stopped || busy) return;
        timer.Stop();
        var remaining = cache.Attempt - DateTimeOffset.UtcNow + Interval;
        timer.Interval = remaining > TimeSpan.Zero && remaining <= Interval ? remaining : TimeSpan.FromSeconds(5);
        timer.Start();
    }

    internal async Task CheckIfDue()
    {
        if (stopped || busy) return;
        timer.Stop();
        var now = DateTimeOffset.UtcNow;
        if (now >= cache.Attempt && now - cache.Attempt < Interval) { Start(); return; }
        busy = true;
        cache = new(now, cache.Latest, false);
        try
        {
            // Read only the release redirect. Never fetch the page or an installer.
            using var request = new HttpRequestMessage(HttpMethod.Head, Releases + "/latest");
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);
            const string prefix = Releases + "/tag/v";
            var location = response.Headers.Location?.OriginalString;
            if (response.StatusCode is HttpStatusCode.Found or HttpStatusCode.MovedPermanently
                && location?.StartsWith(prefix, StringComparison.Ordinal) == true
                && Parse(location[prefix.Length..]) is { } latest)
                cache = new(now, latest.ToString(), true);
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or IOException) { }
        finally
        {
            busy = false;
            if (!stopped)
            {
                try { store.Write(Key, cache); }
                catch (SqliteException) { /* Keep the same interval in memory while SQLite is busy. */ }
                OnPropertyChanged(nameof(Caption));
                OnPropertyChanged(nameof(Status));
                OnPropertyChanged(nameof(Indicator));
                Start();
            }
        }
    }

    public void Dispose()
    {
        stopped = true;
        timer.Stop();
        client.Dispose();
    }
}
