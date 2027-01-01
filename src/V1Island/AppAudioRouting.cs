using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;

namespace V1Island;

// Windows 10 and 11 expose different AudioPolicyConfig IIDs. Keep the private WinRT interface
// isolated so an unsupported Windows build can still use the ordinary mixer.
internal sealed class AppAudioRouting : IDisposable
{
    private const string Prefix = @"\\?\SWD#MMDEVAPI#";
    private const string Suffix = "#{e6327cad-dcec-4949-ae8a-991e976a79d2}";
    private nint factory;

    [DllImport("combase.dll", ExactSpelling = true)]
    private static extern int RoGetActivationFactory(nint name, in Guid iid, out nint result);
    [DllImport("combase.dll", ExactSpelling = true)]
    private static extern int WindowsCreateString([MarshalAs(UnmanagedType.LPWStr)] string text, uint length, out nint handle);
    [DllImport("combase.dll", ExactSpelling = true)]
    private static extern int WindowsDeleteString(nint handle);
    [DllImport("combase.dll", ExactSpelling = true)]
    private static extern nint WindowsGetStringRawBuffer(nint handle, out uint length);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int SetEndpoint(nint self, uint pid, DataFlow flow, Role role, nint id);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int GetEndpoint(nint self, uint pid, DataFlow flow, Role role, out nint id);

    private static nint HString(string? value)
    {
        if (value == null) return 0;
        Marshal.ThrowExceptionForHR(WindowsCreateString(value, (uint)value.Length, out var result));
        return result;
    }

    private T Method<T>(int slot) where T : Delegate
    {
        if (factory == 0)
        {
            var name = HString("Windows.Media.Internal.AudioPolicyConfig");
            try
            {
                Guid iid = OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000)
                    ? new("ab3d4648-e242-459f-b02f-541c70306324")
                    : new("2a59116d-6c4f-45e0-a74f-707e3fef9258");
                Marshal.ThrowExceptionForHR(RoGetActivationFactory(name, iid, out factory));
            }
            finally { WindowsDeleteString(name); }
        }
        // IInspectable (6 slots) followed by 19 audio policy methods.
        var address = Marshal.ReadIntPtr(Marshal.ReadIntPtr(factory), slot * IntPtr.Size);
        return Marshal.GetDelegateForFunctionPointer<T>(address);
    }

    internal string? Get(uint pid, Role role = Role.Multimedia)
    {
        int hr = Method<GetEndpoint>(26)(factory, pid, DataFlow.Render, role, out var id);
        try
        {
            if (hr == unchecked((int)0x80070490)) return null;
            Marshal.ThrowExceptionForHR(hr);
            if (id == 0) return null;
            var ptr = WindowsGetStringRawBuffer(id, out var length);
            var value = Marshal.PtrToStringUni(ptr, (int)length);
            if (string.IsNullOrEmpty(value)) return null;
            if (value.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase) && value.EndsWith(Suffix, StringComparison.OrdinalIgnoreCase))
                return value[Prefix.Length..^Suffix.Length];
            return value;
        }
        finally { if (id != 0) WindowsDeleteString(id); }
    }

    private void Write(uint pid, Role role, string? endpoint)
    {
        var id = HString(endpoint == null ? null : Prefix + endpoint + Suffix);
        try { Marshal.ThrowExceptionForHR(Method<SetEndpoint>(25)(factory, pid, DataFlow.Render, role, id)); }
        finally { if (id != 0) WindowsDeleteString(id); }
    }

    internal void Set(uint pid, string? endpoint)
    {
        if (pid == 0) throw new ArgumentOutOfRangeException(nameof(pid));
        var oldMedia = Get(pid);
        var oldConsole = Get(pid, Role.Console);
        try
        {
            Write(pid, Role.Multimedia, endpoint);
            Write(pid, Role.Console, endpoint);
            if (!string.Equals(Get(pid), endpoint, StringComparison.OrdinalIgnoreCase))
                throw new COMException("Audio endpoint was not applied");
        }
        catch
        {
            Write(pid, Role.Multimedia, oldMedia);
            Write(pid, Role.Console, oldConsole);
            throw;
        }
    }

    public void Dispose()
    {
        if (factory != 0) Marshal.Release(factory);
        factory = 0;
    }
}
