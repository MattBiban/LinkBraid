using System.Runtime.InteropServices;

namespace LinkBraid.Core.Windows;

/// <summary>Reads the problem code Device Manager shows for a device. Only reads, never changes anything.</summary>
internal static class DeviceProblem
{
    private const uint HasProblem = 0x400;

    /// <returns>0 when there is no problem or the device is not there.</returns>
    public static uint Read(string deviceId) =>
        CM_Locate_DevNodeW(out var device, deviceId, 0) == 0
        && CM_Get_DevNode_Status(out var status, out var problem, device, 0) == 0
        && (status & HasProblem) != 0 ? problem : 0;

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] private static extern int CM_Locate_DevNodeW(out uint device, string deviceId, uint flags);
    [DllImport("cfgmgr32.dll")] private static extern int CM_Get_DevNode_Status(out uint status, out uint problem, uint device, uint flags);
}
