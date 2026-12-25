using System.Runtime.InteropServices;

namespace V1Island;

internal static class DisplayLevel
{
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    private struct Monitor
    {
        public nint Handle;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=128)] public string Name;
    }

    [DllImport("dxva2.dll")] private static extern bool GetNumberOfPhysicalMonitorsFromHMONITOR(nint display,out uint count);
    [DllImport("dxva2.dll")] private static extern bool GetPhysicalMonitorsFromHMONITOR(nint display,uint count,[Out] Monitor[] monitors);
    [DllImport("dxva2.dll")] private static extern bool GetMonitorBrightness(nint monitor,out uint min,out uint current,out uint max);
    [DllImport("dxva2.dll")] private static extern bool SetMonitorBrightness(nint monitor,uint value);
    [DllImport("dxva2.dll")] private static extern bool DestroyPhysicalMonitor(nint monitor);

    // DDC transactions can take hundreds of milliseconds. Serialize reads and writes off the dispatcher.
    private static readonly SemaphoreSlim gate = new(1);
    internal static async Task<double?> Access(nint display,double? requested = null)
    {
        await gate.WaitAsync().ConfigureAwait(false);
        try { return await Task.Run<double?>(() =>
        {
            if (display == 0 || !GetNumberOfPhysicalMonitorsFromHMONITOR(display,out var count) || count != 1) return null;
            var monitors = new Monitor[1];
            if (!GetPhysicalMonitorsFromHMONITOR(display,1,monitors)) return null;
            nint handle = monitors[0].Handle;
            try
            {
                if (!GetMonitorBrightness(handle,out uint min,out uint current,out uint max) || max <= min || current < min || current > max) return null;
                if (requested is double value)
                {
                    current = min + (uint)Math.Round((max-min)*Math.Clamp(value,0,100)/100);
                    if (!SetMonitorBrightness(handle,current)) return null;
                }
                return 100d*(current-min)/(max-min);
            }
            finally { DestroyPhysicalMonitor(handle); }
        }).ConfigureAwait(false); }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException) { return null; }
        finally { gate.Release(); }
    }
}
