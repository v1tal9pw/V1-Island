using System.Net.NetworkInformation;
using Microsoft.Win32;
using Windows.Devices.Bluetooth;
using Windows.Devices.Enumeration;

namespace V1Island;

internal sealed record Wireless(string Name, int? Battery);
internal sealed class SystemService : IDisposable
{
    private static readonly string[] BluetoothProperties = ["System.Devices.Aep.IsConnected", "System.Devices.BatteryLife", "System.Devices.Aep.Bluetooth.BatteryLevel"];
    private readonly Dictionary<string, DeviceInformation> bluetooth = new();
    private readonly List<DeviceWatcher> watchers = [];
    private readonly DispatcherTimer timer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(2) };
    private readonly Dictionary<string, (long Size, DateTime Seen, DateTime Start)> downloads = new(StringComparer.OrdinalIgnoreCase);
    private FileSystemWatcher? files;
    private HashSet<string> microphone = [];
    private HashSet<string> camera = [];
    private (bool? Plugged, int? Percent) battery;
    private bool caps, num, internet, initialized, disposed;
    internal IReadOnlyList<Wireless> WirelessDevices => bluetooth.Values.Where(IsConnected).Select(d => new Wireless(d.Name, ReadBattery(d)))
        .GroupBy(d => d.Name).Select(g => g.OrderByDescending(d => d.Battery != null).First()).ToArray();
    internal IReadOnlyCollection<string> Microphone => microphone;
    internal IReadOnlyCollection<string> Camera => camera;
    internal (bool? Plugged, int? Percent) Battery => battery;
    internal event Action<Notice>? Notify;
    internal event Action? Changed;

    internal void Start()
    {
        Poll();
        timer.Tick += (_, _) => Poll();
        timer.Start();
        NetworkChange.NetworkAvailabilityChanged += NetworkChanged;
        SystemEvents.PowerModeChanged += PowerChanged;
        foreach (var filter in new[] { BluetoothDevice.GetDeviceSelector(), BluetoothLEDevice.GetDeviceSelector() })
        {
            try
            {
                var watcher = DeviceInformation.CreateWatcher(filter, BluetoothProperties, DeviceInformationKind.AssociationEndpoint);
                watcher.Added += Added;
                watcher.Updated += Updated;
                watcher.Removed += Removed;
                watchers.Add(watcher);
                watcher.Start();
            }
            catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or ArgumentException or UnauthorizedAccessException) { }
        }
        try
        {
            if (Native.DownloadFolder() is { } folder && Directory.Exists(folder))
            {
                files = new FileSystemWatcher(folder) { NotifyFilter = NotifyFilters.FileName, EnableRaisingEvents = true };
                files.Created += (_, e) => WatchDownload(e.FullPath);
                files.Renamed += (_, e) => WatchDownload(e.FullPath);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint hwnd, nint pid);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern nint GetKeyboardLayout(uint thread);
    private int layout;
    private void Poll()
    {
        if (disposed) return;
        uint thread = GetWindowThreadProcessId(Native.GetForegroundWindow(),0);
        int language = thread == 0 ? 0 : (int)(GetKeyboardLayout(thread).ToInt64() & 65535);
        if (language != 0 && language != layout)
        {
            if (layout != 0)
            {
                try { Notify?.Invoke(new("Клавиатура","Раскладка",System.Globalization.CultureInfo.GetCultureInfo(language).NativeName,Glyph.Keyboard,Key:"layout")); }
                catch (System.Globalization.CultureNotFoundException) { }
            }
            layout = language;
        }
        var newBattery = Native.Battery();
        bool newCaps = Wf.Control.IsKeyLocked(Wf.Keys.CapsLock);
        bool newNum = Wf.Control.IsKeyLocked(Wf.Keys.NumLock);
        bool online = NetworkInterface.GetIsNetworkAvailable();
        var mic = Activity("microphone");
        var cam = Activity("webcam");
        bool changed = newBattery != battery || !mic.SetEquals(microphone) || !cam.SetEquals(camera);
        if (initialized)
        {
            if (online != internet) Notify?.Invoke(new("Сеть", online ? "Сеть подключена" : "Нет подключения к сети", "", Glyph.Network));
            if (newBattery.Plugged != battery.Plugged && newBattery.Plugged.HasValue)
                Notify?.Invoke(new("Питание", newBattery.Plugged == true ? "Питание подключено" : "Питание отключено",
                    newBattery.Percent is { } p ? $"Заряд {p}%" : "", Glyph.Battery));
            if (newBattery is { Percent: <= 15, Plugged: false } && (battery.Percent is null or > 15 || battery.Plugged == true))
                Notify?.Invoke(new("Питание", "Низкий заряд", $"{newBattery.Percent}%", Glyph.Battery, 3));
            if (newCaps != caps) LockChanged("Caps Lock", newCaps);
            if (newNum != num) LockChanged("Num Lock", newNum);
            PrivacyChanged(microphone, mic, "Микрофон", Glyph.Mic);
            PrivacyChanged(camera, cam, "Камера", Glyph.Camera);
        }
        (battery, caps, num, internet, microphone, camera) = (newBattery, newCaps, newNum, online, mic, cam);
        initialized = true;
        if (changed) Changed?.Invoke();
        CheckDownloads();
    }

    private void LockChanged(string name, bool on) => Notify?.Invoke(new("Клавиатура", name, on ? "Включён" : "Выключен", Glyph.Keyboard, Key: name));
    private void PrivacyChanged(HashSet<string> old, HashSet<string> current, string label, string icon)
    {
        foreach (var added in current.Except(old))
            Notify?.Invoke(new(label, $"{label} · используется", added, icon, 2, Key: label + added));
        if (old.Count > 0 && current.Count == 0) Notify?.Invoke(new(label, $"{label} · свободен", "", icon));
    }

    private static HashSet<string> Activity(string capability)
    {
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var root = Registry.CurrentUser.OpenSubKey($@"Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\{capability}");
            if (root == null) return result;
            foreach (var name in root.GetSubKeyNames())
            {
                using var sub = root.OpenSubKey(name);
                if (sub == null) continue;
                if (name == "NonPackaged")
                {
                    foreach (var exe in sub.GetSubKeyNames())
                    {
                        using var item = sub.OpenSubKey(exe);
                        if (Active(item)) result.Add(exe.Split('#').Last());
                    }
                }
                else if (Active(sub)) result.Add(name.Split('_')[0]);
            }
        }
        catch (System.Security.SecurityException) { }
        return result;
    }

    private static bool Active(RegistryKey? key) => key?.GetValue("LastUsedTimeStart") is long start && start > 0 &&
        key.GetValue("LastUsedTimeStop") is long stop && stop == 0;

    private void WatchDownload(string path)
    {
        string extension = Path.GetExtension(path).ToLowerInvariant();
        if (extension is ".part" or ".crdownload" or ".download" or ".tmp" or ".opdownload" || Path.GetFileName(path).StartsWith('.')) return;
        Dispatch(() =>
        {
            if (downloads.Count < 64 || downloads.ContainsKey(path))
                downloads[path] = (-1, DateTime.UtcNow, DateTime.UtcNow);
        });
    }

    private void CheckDownloads()
    {
        var now = DateTime.UtcNow;
        foreach (var (path, status) in downloads.ToArray())
        {
            try
            {
                var info = new FileInfo(path);
                if (!info.Exists || now - status.Start > TimeSpan.FromMinutes(15)) { downloads.Remove(path); continue; }
                if (info.Length != status.Size) { downloads[path] = (info.Length, now, status.Start); continue; }
                if (now - status.Seen < TimeSpan.FromSeconds(2)) continue;
                using var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.None);
                downloads.Remove(path);
                Notify?.Invoke(new("Загрузки", "Файл готов", info.Name, Glyph.Download, Key: path));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    private static bool IsConnected(DeviceInformation info) => info.Properties.TryGetValue(BluetoothProperties[0], out var value) && value is true;
    private static int? ReadBattery(DeviceInformation info)
    {
        foreach (string key in BluetoothProperties.Skip(1))
            if (info.Properties.TryGetValue(key, out var value) && int.TryParse(value?.ToString(), out int level) && level is >= 0 and <= 100) return level;
        return null;
    }

    private void Added(DeviceWatcher watcher, DeviceInformation info) => Dispatch(() =>
    {
        bluetooth[info.Id] = info;
        if (watcher.Status == DeviceWatcherStatus.EnumerationCompleted && IsConnected(info)) BluetoothNotice(info);
        Changed?.Invoke();
    });

    private void Updated(DeviceWatcher watcher, DeviceInformationUpdate update) => Dispatch(() =>
    {
        if (!bluetooth.TryGetValue(update.Id, out var info)) return;
        bool wasConnected = IsConnected(info);
        info.Update(update);
        if (!wasConnected && IsConnected(info) && watcher.Status == DeviceWatcherStatus.EnumerationCompleted) BluetoothNotice(info);
        Changed?.Invoke();
    });

    private void Removed(DeviceWatcher watcher, DeviceInformationUpdate update) => Dispatch(() =>
    {
        bluetooth.Remove(update.Id);
        Changed?.Invoke();
    });

    private void BluetoothNotice(DeviceInformation info) => Notify?.Invoke(new("Bluetooth", "Bluetooth подключён",
        ReadBattery(info) is { } battery ? $"{info.Name} · {battery}%" : info.Name, Glyph.Bluetooth, Key: "bt:" + info.Name));

    private void Dispatch(Action callback) => Application.Current.Dispatcher.BeginInvoke(() => { if (!disposed) callback(); });
    private void NetworkChanged(object? sender, NetworkAvailabilityEventArgs args) => Dispatch(Poll);
    private void PowerChanged(object sender, PowerModeChangedEventArgs args) => Dispatch(Poll);

    public void Dispose()
    {
        disposed = true;
        timer.Stop();
        NetworkChange.NetworkAvailabilityChanged -= NetworkChanged;
        SystemEvents.PowerModeChanged -= PowerChanged;
        foreach (var watcher in watchers)
        {
            watcher.Added -= Added;
            watcher.Updated -= Updated;
            watcher.Removed -= Removed;
            if (watcher.Status is DeviceWatcherStatus.Started or DeviceWatcherStatus.EnumerationCompleted) watcher.Stop();
        }
        files?.Dispose();
    }
}