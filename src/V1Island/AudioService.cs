using System.Diagnostics;
using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;

namespace V1Island;

internal sealed record Endpoint(string Id, string Name);
internal sealed record AppSession(uint Id, string Name, double Volume, bool Muted, string Output, string OutputId, bool Active);
internal sealed class AudioService : IMMNotificationClient, IDisposable
{
    private readonly MMDeviceEnumerator enumerator = new();
    private readonly AppAudioRouting routing = new();
    private MMDevice? output;
    private MMDevice? input;
    private string? outputId;
    private string? inputId;
    private float lastVolume;
    private bool lastMute;
    private bool? lastMic;
    private bool disposed;
    private bool initialized;
    private Dictionary<string, string> headphones = new();
    internal event Action? Changed;
    internal event Action<Notice>? Notify;
    internal bool Available => output != null;
    internal string? OutputId => outputId;
    internal string? InputId => inputId;
    internal double Volume => Read(() => (output?.AudioEndpointVolume.MasterVolumeLevelScalar ?? 0) * 100);
    internal bool Muted => Read(() => output?.AudioEndpointVolume.Mute ?? false);
    internal bool? MicMuted => Read(() => input?.AudioEndpointVolume.Mute);

    internal void Start()
    {
        Read(() => enumerator.RegisterEndpointNotificationCallback(this));
        RefreshDevices();
    }

    private void RefreshDevices()
    {
        if (disposed) return;
        var newOutput = Default(DataFlow.Render);
        var newInput = Default(DataFlow.Capture);
        Update(ref output, ref outputId, newOutput, OutputChanged, DataFlow.Render);
        Update(ref input, ref inputId, newInput, InputChanged, DataFlow.Capture);
        lastVolume = (float)Volume;
        lastMute = Muted;
        lastMic = MicMuted;
        RefreshHeadphones();
        initialized = true;
        Changed?.Invoke();
    }

    private MMDevice? Default(DataFlow flow) => Read(() => enumerator.GetDefaultAudioEndpoint(flow, Role.Multimedia));

    private void Update(ref MMDevice? current, ref string? id, MMDevice? device, AudioEndpointVolumeNotificationDelegate handler, DataFlow flow)
    {
        if (device?.ID == id)
        {
            device?.Dispose();
            return;
        }
        var old = current;
        if (old != null) Read(() => { old.AudioEndpointVolume.OnVolumeNotification -= handler; return true; });
        string? previous = Read(() => old?.FriendlyName);
        current = device;
        id = device?.ID;
        old?.Dispose();
        if (device != null) Read(() => { device.AudioEndpointVolume.OnVolumeNotification += handler; return true; });
        if (!initialized) return;
        if (flow == DataFlow.Capture)
        {
            Notify?.Invoke(new("Микрофон", "Устройство ввода изменилось", device?.FriendlyName ?? "Микрофон недоступен", Glyph.Mic));
            return;
        }
        Notify?.Invoke(new("Аудиоустройства", "Вывод звука изменился", device?.FriendlyName ?? previous ?? "Устройство недоступно", Glyph.Headphones));
    }

    private void RefreshHeadphones()
    {
        var connected = Read(() =>
        {
            var devices = enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active);
            var result = new Dictionary<string, string>();
            foreach (var device in devices)
            {
                using (device) if (Headphones(device)) result[device.ID] = device.FriendlyName;
            }
            return result;
        });
        if (connected == null) return;
        if (initialized)
        {
            foreach (var (id, name) in connected.Where(entry => !headphones.ContainsKey(entry.Key)))
                Notify?.Invoke(new("Аудиоустройства", "Наушники подключены", name, Glyph.Headphones, Key: id));
            foreach (var (id, name) in headphones.Where(entry => !connected.ContainsKey(entry.Key)))
                Notify?.Invoke(new("Аудиоустройства", "Наушники отключены", name, Glyph.Headphones, Key: id));
        }
        headphones = connected;
    }

    private static bool Headphones(MMDevice device)
    {
        return Read(() =>
        {
            var key = new PropertyKey(new Guid("1DA5D803-D492-4EDD-8C23-E0C0FFEE7F0E"), 0);
            return device.Properties.Contains(key) && Convert.ToInt32(device.Properties[key].Value) is 3 or 5;
        });
    }

    private void OutputChanged(AudioVolumeNotificationData data) => Application.Current.Dispatcher.BeginInvoke(() =>
    {
        if (disposed) return;
        float volume = data.MasterVolume * 100;
        if (Math.Abs(volume - lastVolume) >= .5 || data.Muted != lastMute)
        {
            lastVolume = volume;
            lastMute = data.Muted;
            Notify?.Invoke(new("Громкость", data.Muted ? "Звук выключен" : "Громкость", $"{volume:0}%", Glyph.Volume, Progress: data.Muted ? 0 : volume / 100));
        }
        Changed?.Invoke();
    });

    private void InputChanged(AudioVolumeNotificationData data) => Application.Current.Dispatcher.BeginInvoke(() =>
    {
        if (disposed) return;
        if (lastMic != data.Muted)
            Notify?.Invoke(new("Микрофон", data.Muted ? "Микрофон выключен" : "Микрофон включён", input?.FriendlyName ?? "", Glyph.Mic, Priority: 2, Key: "mic-mute", MicMuted: data.Muted));
        lastMic = data.Muted;
        Changed?.Invoke();
    });

    internal void SetVolume(double value) => Read(() =>
    {
        if (output != null) output.AudioEndpointVolume.MasterVolumeLevelScalar = (float)Math.Clamp(value / 100, 0, 1);
        return true;
    });

    internal void ToggleMute(bool microphone) => Read(() =>
    {
        var endpoint = microphone ? input : output;
        if (endpoint != null) endpoint.AudioEndpointVolume.Mute = !endpoint.AudioEndpointVolume.Mute;
        return true;
    });

    internal Endpoint[] Endpoints(DataFlow flow) => Read(() =>
    {
        var devices = enumerator.EnumerateAudioEndPoints(flow, DeviceState.Active);
        return devices.Select(d => { using (d) return new Endpoint(d.ID, d.FriendlyName); }).ToArray();
    }) ?? [];

    internal bool Select(string id)
    {
        return Read(() =>
        {
            using var device = enumerator.GetDevice(id);
            if (device.State != DeviceState.Active) return false;
            object policy = new PolicyClient();
            try
            {
                var config = (IPolicyConfig)policy;
                foreach (var role in new[] { Role.Console, Role.Multimedia, Role.Communications })
                    Marshal.ThrowExceptionForHR(config.SetDefaultEndpoint(id, role));
                return true;
            }
            finally { Marshal.ReleaseComObject(policy); }
        });
    }

    internal Dictionary<uint,float> Peaks()
    {
        var levels = new Dictionary<uint,float>();
        EachSession((session,_) =>
        {
            if (session.State != AudioSessionState.AudioSessionStateActive) return;
            uint id = session.GetProcessID;
            levels[id] = Math.Max(levels.GetValueOrDefault(id), session.AudioMeterInformation.MasterPeakValue);
        });
        return levels;
    }

    internal AppSession[] Mixer()
    {
        var apps = new List<AppSession>();
        EachSession((session, device) =>
        {
            uint pid = session.GetProcessID;
            if (pid == 0 || session.State == AudioSessionState.AudioSessionStateExpired) return;
            apps.Add(new AppSession(pid, ProcessLabel(pid), session.SimpleAudioVolume.Volume * 100,
                session.SimpleAudioVolume.Mute, device.FriendlyName, device.ID,
                session.State == AudioSessionState.AudioSessionStateActive));
        });
        // After migration Windows may keep the previous inactive session alive.
        return apps.OrderByDescending(s => s.Active).DistinctBy(s => s.Id)
            .OrderBy(s => s.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
    }

    internal string? AppOutput(uint pid) => Read(() => routing.Get(pid));

    internal bool RouteApp(AppSession app, string? endpoint) => Read(() =>
    {
        if (app.Id == 0 || ProcessLabel(app.Id) != app.Name || app.Name == $"PID {app.Id}") return false;
        if (endpoint != null && !Endpoints(DataFlow.Render).Any(d => d.Id == endpoint)) return false;
        routing.Set(app.Id, endpoint);
        return true;
    });

    internal void MuteApp(uint pid, bool mute) => EachSession((session, _) =>
    {
        if (session.GetProcessID == pid) session.SimpleAudioVolume.Mute = mute;
    });

    internal void SetAppVolume(uint pid, double value) => EachSession((session, _) =>
    {
        if (session.GetProcessID == pid) session.SimpleAudioVolume.Volume = (float)Math.Clamp(value / 100, 0, 1);
    });

    private void EachSession(Action<AudioSessionControl, MMDevice> action)
    {
        var devices = Read(() => enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active));
        if (devices == null) return;
        foreach (var device in devices)
        {
            using (device) Read(() =>
            {
                var manager = device.AudioSessionManager;
                manager.RefreshSessions();
                var sessions = manager.Sessions;
                for (int i = 0; i < sessions.Count; ++i)
                {
                    using var session = sessions[i];
                    Read(() => { action(session, device); return true; });
                }
                return true;
            });
        }
    }

    private static string ProcessLabel(uint pid)
    {
        try { using var process = Process.GetProcessById((int)pid); return process.ProcessName; }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { return $"PID {pid}"; }
    }

    private static T? Read<T>(Func<T> action)
    {
        try { return action(); }
        catch (Exception ex) when (ex is COMException or InvalidCastException or UnauthorizedAccessException) { return default; }
    }

    private void Schedule() => Application.Current.Dispatcher.BeginInvoke(RefreshDevices);
    public void OnDefaultDeviceChanged(DataFlow flow, Role role, string deviceId) { if (role == Role.Multimedia) Schedule(); }
    public void OnDeviceAdded(string id) => Schedule();
    public void OnDeviceRemoved(string id) => Schedule();
    public void OnDeviceStateChanged(string id, DeviceState state) => Schedule();
    public void OnPropertyValueChanged(string id, PropertyKey key) { }

    public void Dispose()
    {
        disposed = true;
        Read(() => enumerator.UnregisterEndpointNotificationCallback(this));
        if (output != null) output.AudioEndpointVolume.OnVolumeNotification -= OutputChanged;
        if (input != null) input.AudioEndpointVolume.OnVolumeNotification -= InputChanged;
        output?.Dispose();
        input?.Dispose();
        routing.Dispose();
        enumerator.Dispose();
    }

    [ComImport, Guid("870AF99C-171D-4F9E-AF0D-E63DF40C2BC9")]
    private class PolicyClient { }

    [ComImport, Guid("F8679F50-850A-41CF-9C72-430F290290C8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPolicyConfig
    {
        [PreserveSig] int GetMixFormat();
        [PreserveSig] int GetDeviceFormat();
        [PreserveSig] int ResetDeviceFormat();
        [PreserveSig] int SetDeviceFormat();
        [PreserveSig] int GetProcessingPeriod();
        [PreserveSig] int SetProcessingPeriod();
        [PreserveSig] int GetShareMode();
        [PreserveSig] int SetShareMode();
        [PreserveSig] int GetPropertyValue();
        [PreserveSig] int SetPropertyValue();
        [PreserveSig] int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string id, Role role);
    }
}