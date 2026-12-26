using System.Runtime.InteropServices.WindowsRuntime;
using System.Windows.Media.Imaging;
using Windows.Media.Control;
using Session = Windows.Media.Control.GlobalSystemMediaTransportControlsSession;

namespace V1Island;

internal sealed record Track(string Title, string Artist, BitmapSource? Art, Color? Accent, bool Playing);
internal sealed class MediaService : IDisposable
{
    private GlobalSystemMediaTransportControlsSessionManager? manager;
    private Session? session;
    private Dispatcher Dispatcher => Application.Current.Dispatcher;
    private int revision;
    internal int TrackVersion { get; private set; }
    private bool disposed;
    private bool? lastPlaying;
    private (string Source, string Title, string Artist)? lastSong;
    internal Track? Current { get; private set; }
    internal event Action? Changed;
    internal event Action<Notice>? Notify;
    internal bool Failed { get; private set; }
    internal IReadOnlyList<Session> Sessions => manager?.GetSessions() is { } sessions ? sessions.ToArray() : [];
    internal Session? Selected { get; private set; }
    internal bool CanSeek => session?.GetPlaybackInfo()?.Controls.IsPlaybackPositionEnabled == true;
    internal bool CanToggle => session?.GetPlaybackInfo()?.Controls is { } c && (c.IsPlayPauseToggleEnabled || c.IsPlayEnabled || c.IsPauseEnabled);
    internal bool CanBack => session?.GetPlaybackInfo()?.Controls.IsPreviousEnabled == true;
    internal bool CanNext => session?.GetPlaybackInfo()?.Controls.IsNextEnabled == true;

    internal async Task Start()
    {
        try
        {
            manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            if (disposed) return;
            manager.CurrentSessionChanged += SessionChanged;
            manager.SessionsChanged += SessionsChanged;
            Attach();
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or UnauthorizedAccessException)
        {
            Failed = true;
            Changed?.Invoke();
        }
    }

    private void SessionChanged(GlobalSystemMediaTransportControlsSessionManager sender, CurrentSessionChangedEventArgs args) =>
        Dispatcher.BeginInvoke(Attach);
    private void SessionsChanged(GlobalSystemMediaTransportControlsSessionManager sender, SessionsChangedEventArgs args) =>
        Dispatcher.BeginInvoke(Attach);

    internal void Select(Session? selected)
    {
        Selected = selected;
        Attach();
    }

    private void Attach()
    {
        if (disposed || manager == null) return;
        if (Selected != null && !Sessions.Contains(Selected)) Selected = null;
        var active = Selected ?? manager.GetCurrentSession();
        if (active == session) { Changed?.Invoke(); return; }
        Detach();
        session = active;
        TrackVersion++;
        lastPlaying = null;
        revision++;
        Current = null;
        if (session != null)
        {
            session.MediaPropertiesChanged += PropertiesChanged;
            session.PlaybackInfoChanged += PlaybackChanged;
            _ = ReadTrack(false);
        }
        Changed?.Invoke();
    }

    private void Detach()
    {
        if (session == null) return;
        session.MediaPropertiesChanged -= PropertiesChanged;
        session.PlaybackInfoChanged -= PlaybackChanged;
    }

    private void PropertiesChanged(Session sender, MediaPropertiesChangedEventArgs args) =>
        Dispatcher.BeginInvoke(() => { if (!disposed && sender == session) _ = ReadTrack(true); });

    private void PlaybackChanged(Session sender, PlaybackInfoChangedEventArgs args) =>
        Dispatcher.BeginInvoke(() =>
        {
            if (disposed || sender != session) return;
            bool playing = IsPlaying;
            if (Current is { } track && lastPlaying != playing)
            {
                lastPlaying = playing;
                Current = track with { Playing = playing };
                Notify?.Invoke(new("Музыка", playing ? "Воспроизведение" : "Пауза", track.Title, Glyph.Play, Key: "playback"));
            }
            Changed?.Invoke();
        });

    private bool IsPlaying => session?.GetPlaybackInfo()?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;

    private async Task ReadTrack(bool announce, int retry = 0)
    {
        if (session is not { } current) return;
        if (announce) TrackVersion++;
        int request = ++revision;
        try
        {
            var props = await current.TryGetMediaPropertiesAsync();
            if (props == null || request != revision || disposed) return;
            BitmapSource? artwork = null;
            Color? accent = null;
            try
            {
                if (props.Thumbnail is { } thumbnail)
                {
                    using var stream = await thumbnail.OpenReadAsync();
                    using var view = stream.AsStreamForRead();
                    var bitmap = new BitmapImage();
                    bitmap.BeginInit();
                    bitmap.DecodePixelWidth = 160;
                    bitmap.CacheOption = BitmapCacheOption.OnLoad;
                    bitmap.StreamSource = view;
                    bitmap.EndInit();
                    bitmap.Freeze();
                    artwork = bitmap;
                    var sample = new TransformedBitmap(bitmap, new ScaleTransform(1d / bitmap.PixelWidth, 1d / bitmap.PixelHeight));
                    var pixels = new byte[4];
                    new FormatConvertedBitmap(sample, PixelFormats.Bgra32, null, 0).CopyPixels(pixels, 4, 0);
                    accent = Color.FromRgb((byte)(70 + pixels[2] * .7), (byte)(92 + pixels[1] * .63), (byte)(110 + pixels[0] * .55));
                }
            }
            catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or IOException or NotSupportedException or ArgumentException or UnauthorizedAccessException) { }
            if (request != revision || disposed || current != session) return;
            // Some players replace the Windows media session when Next is pressed.
            // Keep the last nonempty metadata across that brief disconnect.
            var song = (Source: current.SourceAppUserModelId, Title: props.Title, Artist: props.Artist);
            bool samePlayer = lastSong?.Source == song.Source;
            bool different = lastSong != song;
            if (!different && artwork == null && Current is { Art: not null } previous)
            {
                artwork = previous.Art;
                accent = previous.Accent;
            }
            if (retry > 0 && !different && artwork == null)
            {
                _ = RetryArtworkAsync(request, retry);
                return;
            }
            Current = string.IsNullOrWhiteSpace(props.Title) ? null : new(props.Title, props.Artist, artwork, accent, IsPlaying);
            lastPlaying = IsPlaying;
            if (Current != null) lastSong = song;
            if ((announce || samePlayer) && different && Current is { } track)
                Notify?.Invoke(new("Музыка", track.Title, track.Artist, Glyph.Music, Key: "track"));
            Changed?.Invoke();
            if (Current is { Art: null }) _ = RetryArtworkAsync(request, retry);
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or UnauthorizedAccessException)
        {
            if (request == revision && !disposed) Changed?.Invoke();
        }
    }

    private async Task RetryArtworkAsync(int request, int retry)
    {
        if (retry >= 4) return;
        await Task.Delay(100 << retry);
        if (!disposed && revision == request) await ReadTrack(false, retry + 1);
    }

    internal (TimeSpan Position, TimeSpan Duration, TimeSpan Start) Timeline()
    {
        var timeline = session?.GetTimelineProperties();
        if (timeline == null) return default;
        var duration = timeline.EndTime - timeline.StartTime;
        var position = timeline.Position - timeline.StartTime;
        if (position < TimeSpan.Zero) position = TimeSpan.Zero;
        if (duration <= TimeSpan.Zero) return default;
        if (IsPlaying && timeline.LastUpdatedTime > DateTimeOffset.UtcNow.AddDays(-1))
        {
            double elapsed = Math.Max(0, (DateTimeOffset.UtcNow - timeline.LastUpdatedTime).TotalSeconds);
            position += TimeSpan.FromSeconds(elapsed * (session?.GetPlaybackInfo()?.PlaybackRate ?? 1));
        }
        return (position > duration ? duration : position, duration, timeline.StartTime);
    }

    internal async Task<bool> Send(string command, double fraction = 0)
    {
        if (session is not { } target) return false;
        try
        {
            if (command == "pause") return !IsPlaying || await target.TryPauseAsync();
            if (command == "prev") return CanBack && await target.TrySkipPreviousAsync();
            if (command == "next") return CanNext && await target.TrySkipNextAsync();
            if (command == "seek")
            {
                var (_, duration, start) = Timeline();
                return CanSeek && duration > TimeSpan.Zero && await target.TryChangePlaybackPositionAsync(start.Ticks + (long)(duration.Ticks * Math.Clamp(fraction, 0, 1)));
            }
            if (!CanToggle) return false;
            if (target.GetPlaybackInfo()?.Controls.IsPlayPauseToggleEnabled == true) return await target.TryTogglePlayPauseAsync();
            return IsPlaying ? await target.TryPauseAsync() : await target.TryPlayAsync();
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or UnauthorizedAccessException) { return false; }
    }

    public void Dispose()
    {
        disposed = true;
        Detach();
        if (manager == null) return;
        manager.CurrentSessionChanged -= SessionChanged;
        manager.SessionsChanged -= SessionsChanged;
    }
}