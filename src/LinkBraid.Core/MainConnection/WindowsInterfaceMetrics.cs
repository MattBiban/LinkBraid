using System.ComponentModel;
using System.Runtime.InteropServices;

namespace LinkBraid.Core.MainConnection;

/// <summary>Reads and writes the IPv4 interface metric. Reading works for everyone, writing needs administrator rights.</summary>
public sealed class WindowsInterfaceMetrics : IInterfaceMetrics
{
    private const ushort IPv4 = 2;

    // MIB_IPINTERFACE_ROW is 168 bytes. Only these fields are used, everything else is written back as Windows returned it.
    private const int RowSize = 168, FamilyAt = 0, LuidAt = 8, AutomaticAt = 44, SitePrefixAt = 144, MetricAt = 148;

    public (bool IsAutomatic, uint Metric)? Read(ulong luid) =>
        ReadRow(luid) is { } row ? (row[AutomaticAt] != 0, BitConverter.ToUInt32(row, MetricAt)) : null;

    public void Write(ulong luid, bool isAutomatic, uint metric)
    {
        if (ReadRow(luid) is not { } row) return;
        row[AutomaticAt] = isAutomatic ? (byte)1 : (byte)0;
        if (!isAutomatic) BitConverter.TryWriteBytes(row.AsSpan(MetricAt), metric);
        BitConverter.TryWriteBytes(row.AsSpan(SitePrefixAt), 0u); // Windows refuses an IPv4 row that has this set
        var error = SetIpInterfaceEntry(row);
        if (error != 0) throw new Win32Exception(error);
    }

    private static byte[]? ReadRow(ulong luid)
    {
        var row = new byte[RowSize];
        BitConverter.TryWriteBytes(row.AsSpan(FamilyAt), IPv4);
        BitConverter.TryWriteBytes(row.AsSpan(LuidAt), luid);
        return GetIpInterfaceEntry(row) == 0 ? row : null;
    }

    [DllImport("iphlpapi.dll")] private static extern int GetIpInterfaceEntry([In, Out] byte[] row);
    [DllImport("iphlpapi.dll")] private static extern int SetIpInterfaceEntry([In, Out] byte[] row);
}
