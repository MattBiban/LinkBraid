using System.Diagnostics;
using System.Runtime.InteropServices;

namespace LinkBraid.App;

/// <summary>Reconnects WiFi to a network Windows already knows. Never changes a WiFi profile.</summary>
internal static class WiFi
{
    private const int NameLength = 256;
    private const int ProfileSize = NameLength * 2 + 4;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ConnectionParameters
    {
        public int Mode; // 0: use a saved profile
        public string Profile;
        public nint Network, Stations;
        public int NetworkType; // 3: any
        public int Flags;
    }

    /// <summary>Tries the network that was used before, then the first known one. Opens Windows' own WiFi list when that does not work.</summary>
    public static void Connect(Guid adapter, string? lastNetwork)
    {
        if (!TryConnect(adapter, lastNetwork)) Process.Start(new ProcessStartInfo("ms-availablenetworks:") { UseShellExecute = true });
    }

    private static bool TryConnect(Guid adapter, string? lastNetwork)
    {
        if (WlanOpenHandle(2, 0, out _, out var wlan) != 0) return false;
        try
        {
            var known = Profiles(wlan, adapter);
            var profile = known.Find(p => p == lastNetwork) ?? known.FirstOrDefault();
            if (profile is null) return false;
            var parameters = new ConnectionParameters { Profile = profile, NetworkType = 3 };
            return WlanConnect(wlan, adapter, parameters, 0) == 0;
        }
        finally
        {
            WlanCloseHandle(wlan, 0);
        }
    }

    private static List<string> Profiles(nint wlan, Guid adapter)
    {
        if (WlanGetProfileList(wlan, adapter, 0, out var list) != 0) return [];
        try
        {
            return [.. Enumerable.Range(0, Marshal.ReadInt32(list)).Select(i => Marshal.PtrToStringUni(list + 8 + i * ProfileSize)!)];
        }
        finally
        {
            WlanFreeMemory(list);
        }
    }

    [DllImport("wlanapi.dll")] private static extern int WlanOpenHandle(int version, nint reserved, out int negotiated, out nint handle);
    [DllImport("wlanapi.dll")] private static extern int WlanCloseHandle(nint handle, nint reserved);
    [DllImport("wlanapi.dll")] private static extern int WlanGetProfileList(nint handle, in Guid adapter, nint reserved, out nint list);
    [DllImport("wlanapi.dll")] private static extern int WlanConnect(nint handle, in Guid adapter, in ConnectionParameters parameters, nint reserved);
    [DllImport("wlanapi.dll")] private static extern void WlanFreeMemory(nint memory);
}
