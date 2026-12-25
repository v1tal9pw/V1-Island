using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

namespace V1Island;

internal static class Native
{
    [DllImport("user32.dll")] internal static extern short GetAsyncKeyState(int key);
    internal const int HotkeyMessage = 0x312;
    internal const int MouseActivateMessage = 0x21;
    internal const int DeviceChangeMessage = 0x219;
    internal const int RawInputMessage = 0xFF;
    internal const int DisplayChangeMessage = 0x7E;
    internal const int DpiChangeMessage = 0x2E0;
    internal const int ProcessActivateMessage = 0x8001;
    internal const int ProcessExitMessage = 0x8002;
    internal const string Title = "V1 Island";

    [StructLayout(LayoutKind.Sequential)] internal struct Rect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] internal struct Point { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] internal struct Margins { public int Left, Right, Top, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct RawDevice { public ushort Page, Usage; public uint Flags; public nint Target; }
    [StructLayout(LayoutKind.Sequential)] private struct RawMouse
    {
        public uint Type, Size; public nint Device, Parameter;
        public ushort Flags, Padding, Buttons, Data; public uint State; public int X, Y; public uint Extra;
    }
    [StructLayout(LayoutKind.Sequential)] private struct DeviceFilter { public int Size, Type, Reserved; public Guid Class; public short Name; }
    [StructLayout(LayoutKind.Sequential)] private struct Power { public byte Source, Flags, Percent, Saver; public uint Lifetime, FullLifetime; }
    [StructLayout(LayoutKind.Sequential)] internal struct FileTime { public uint Low, High; public readonly ulong Value => ((ulong)High << 32) + Low; }
    [StructLayout(LayoutKind.Sequential)] internal struct MemoryStatus
    {
        public uint Size, Load;
        public ulong Total, Available, Page, AvailablePage, Virtual, AvailableVirtual, ExtendedVirtual;
    }

    [DllImport("user32.dll")] internal static extern bool SetWindowPos(nint hwnd, nint after, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll")] private static extern int GetWindowLongW(nint hwnd, int index);
    [DllImport("user32.dll")] private static extern int SetWindowLongW(nint hwnd, int index, int value);

    internal static void MakeClickThrough(nint hwnd)
    {
        const int extendedStyle = -20, transparent = 0x20, noActivate = 0x08000000;
        SetWindowLongW(hwnd, extendedStyle, GetWindowLongW(hwnd, extendedStyle) | transparent | noActivate);
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct GuiThreadInfo
    {
        public uint Size, Flags;
        public nint Active, Focus, Capture, MenuOwner, MoveSize, Caret;
        public Rect CaretRect;
    }

    [DllImport("user32.dll")] private static extern bool GetGUIThreadInfo(uint threadId, ref GuiThreadInfo info);

    internal static bool MovingOrSizingWindow()
    {
        const uint inMoveSize = 0x0002;
        var info = new GuiThreadInfo { Size = (uint)Marshal.SizeOf<GuiThreadInfo>() };
        return GetGUIThreadInfo(0, ref info) && ((info.Flags & inMoveSize) != 0 || info.MoveSize != 0);
    }

    [DllImport("user32.dll")] internal static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] internal static extern bool GetWindowRect(nint hwnd, out Rect rect);
    [DllImport("user32.dll")] internal static extern bool GetCursorPos(out Point point);
    [DllImport("user32.dll")] internal static extern nint WindowFromPoint(Point point);
    [DllImport("user32.dll")] private static extern bool RegisterRawInputDevices(in RawDevice device, uint count, uint size);
    [DllImport("user32.dll")] private static extern uint GetRawInputData(nint handle, uint command, out RawMouse data, ref uint size, uint headerSize);
    [DllImport("user32.dll")] internal static extern bool RegisterHotKey(nint hwnd, int id, uint modifiers, uint key);
    [DllImport("user32.dll")] internal static extern bool UnregisterHotKey(nint hwnd, int id);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] internal static extern nint FindWindow(string? className, string title);
    [DllImport("user32.dll")] internal static extern bool PostMessage(nint hwnd, int msg, nint wParam, nint lParam);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(nint hwnd, StringBuilder name, int maximum);
    [DllImport("user32.dll")] internal static extern nint MonitorFromPoint(Point point, int flags);
    [DllImport("shcore.dll")] private static extern int GetDpiForMonitor(nint monitor, int type, out uint x, out uint y);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern nint RegisterDeviceNotification(nint hwnd, in DeviceFilter filter, int flags);
    [DllImport("user32.dll")] internal static extern bool UnregisterDeviceNotification(nint handle);
    [DllImport("dwmapi.dll")] private static extern int DwmExtendFrameIntoClientArea(nint hwnd, in Margins margins);
    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(nint hwnd, int attribute, in int value, int size);
    [DllImport("kernel32.dll")] private static extern bool GetSystemPowerStatus(out Power power);
    [DllImport("kernel32.dll")] internal static extern bool GetSystemTimes(out FileTime idle, out FileTime kernel, out FileTime user);
    [DllImport("kernel32.dll")] internal static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);
    [DllImport("shell32.dll")] private static extern int SHGetKnownFolderPath(in Guid folder, uint flags, nint token, out nint path);

    internal static double ScreenScale(Wf.Screen screen)
    {
        var monitor = MonitorFromPoint(new() { X = screen.Bounds.X + 1, Y = screen.Bounds.Y + 1 }, 2);
        return GetDpiForMonitor(monitor, 0, out uint dpi, out _) == 0 ? dpi / 96d : 1;
    }

    internal static bool Acrylic(nint hwnd, bool enabled)
    {
        var margins = new Margins { Left = enabled ? -1 : 0 };
        DwmExtendFrameIntoClientArea(hwnd, margins);
        DwmSetWindowAttribute(hwnd, 20, Ui.WhiteTheme ? 0 : 1, 4);
        DwmSetWindowAttribute(hwnd, 33, 1, 4);
        return DwmSetWindowAttribute(hwnd, 38, enabled ? 3 : 1, 4) == 0 && enabled;
    }

    internal static bool Fullscreen(nint own, Wf.Screen screen)
    {
        var top = GetForegroundWindow();
        if (top == own || top == 0 || !GetWindowRect(top, out var r)) return false;
        var name = new StringBuilder(128);
        if (GetClassName(top, name, name.Capacity) == 0) return false;
        if (name.ToString() is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd") return false;
        var bounds = screen.Bounds;
        return r.Left <= bounds.Left + 2 && r.Top <= bounds.Top + 2 &&
            r.Right >= bounds.Right - 2 && r.Bottom >= bounds.Bottom - 2;
    }

    internal static void WatchMouse(nint hwnd, bool enabled)
    {
        var device = new RawDevice { Page = 1, Usage = 2, Flags = enabled ? 0x100u : 1u, Target = enabled ? hwnd : 0 };
        RegisterRawInputDevices(in device, 1, (uint)Marshal.SizeOf<RawDevice>());
    }

    internal static bool MousePressed(nint handle)
    {
        uint size = (uint)Marshal.SizeOf<RawMouse>();
        uint header = (uint)(IntPtr.Size * 2 + 8);
        return GetRawInputData(handle, 0x10000003, out var input, ref size, header) == size &&
            input.Type == 0 && (input.Buttons & 0x155) != 0;
    }

    internal static nint WatchUsb(nint hwnd)
    {
        var filter = new DeviceFilter { Type = 5, Size = Marshal.SizeOf<DeviceFilter>() };
        return RegisterDeviceNotification(hwnd, in filter, 4);
    }

    internal static bool UsbArrival(nint wParam, nint lParam)
    {
        if (wParam != 0x8000 || lParam == 0 || Marshal.ReadInt32(lParam, 4) != 5) return false;
        int chars = Math.Max(0, (Marshal.ReadInt32(lParam) - 28) / 2);
        return Marshal.PtrToStringUni(lParam + 28, chars)?.StartsWith(@"\\?\USB#", StringComparison.OrdinalIgnoreCase) == true;
    }

    internal static (bool? Plugged, int? Percent) Battery()
    {
        if (!GetSystemPowerStatus(out var power)) return default;
        return (power.Source == 255 ? null : power.Source == 1, power.Percent == 255 || (power.Flags & 128) != 0 ? null : power.Percent);
    }

    internal static string? DownloadFolder()
    {
        var id = new Guid("374DE290-123F-4565-9164-39C4925E467B");
        if (SHGetKnownFolderPath(id, 0, 0, out nint path) != 0) return null;
        try { return Marshal.PtrToStringUni(path); }
        finally { Marshal.FreeCoTaskMem(path); }
    }

    internal static void AutoStart(bool enabled)
    {
        using var key = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run");
        if (enabled && Environment.ProcessPath is { } exe) key.SetValue("V1Island", $"\"{exe}\" --background");
        else key.DeleteValue("V1Island", false);
    }
}
