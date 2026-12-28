using System.Net;
using System.Runtime.InteropServices;
using LinkBraid.Core.MainConnection;

namespace LinkBraid.Core.Windows;

/// <summary>The parts of Windows' IP Helper library that .NET does not expose.</summary>
internal static class IpHelper
{
    private const ushort IPv4 = 2;
    private const int RowsStartAt = 8; // every table starts with a row count, padded to 8 bytes

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct InterfaceRow // MIB_IF_ROW2
    {
        public ulong Luid;
        public uint Index;
        public Guid Id;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 257)] public string Alias;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 257)] public string Description;
        public uint PhysicalAddressLength;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 32)] public byte[] PhysicalAddress;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 32)] public byte[] PermanentPhysicalAddress;
        public uint Mtu, Type, TunnelType, MediaType, PhysicalMedium, AccessType, DirectionType;
        public byte Flags;
        public uint OperationalStatus, AdminStatus, MediaConnectState;
        public Guid NetworkId;
        public uint ConnectionType;
        public ulong TransmitLinkSpeed, ReceiveLinkSpeed;
        public ulong InOctets, InUnicastPackets, InOtherPackets, InDiscards, InErrors, InUnknown, InUnicastOctets, InMulticastOctets, InBroadcastOctets;
        public ulong OutOctets, OutUnicastPackets, OutOtherPackets, OutDiscards, OutErrors, OutUnicastOctets, OutMulticastOctets, OutBroadcastOctets;
        public ulong OutQueueLength;

        public readonly bool IsHardware => (Flags & 1) != 0;
        public readonly bool IsFilter => (Flags & 2) != 0;
        public readonly bool IsLoopback => Type == 24;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct SocketAddress // SOCKADDR_INET
    {
        public ushort Family;
        public ushort Port;
        public uint Address;
        private readonly uint _rest1, _rest2, _rest3, _rest4, _rest5; // 28 bytes in total, room for IPv6

        public readonly IPAddress? IPv4Address => Family == IPv4 ? new IPAddress(Address) : null;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    public struct RouteRow // MIB_IPFORWARD_ROW2
    {
        public ulong Luid;
        public uint Index;
        public SocketAddress Destination;
        public byte PrefixLength;
        private readonly byte _pad1, _pad2, _pad3;
        public SocketAddress NextHop;
        public byte SitePrefixLength;
        private readonly byte _pad4, _pad5, _pad6;
        public uint ValidLifetime, PreferredLifetime, Metric, Protocol;
        public byte Loopback, Autoconfigure, Publish, Immortal;
        public uint Age, Origin;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct AddressRow // MIB_UNICASTIPADDRESS_ROW
    {
        public ulong AddressPart1, AddressPart2, AddressPart3;
        public uint AddressPart4;
        private readonly uint _pad;
        public ulong Luid;
        public uint Index, PrefixOrigin, SuffixOrigin, ValidLifetime, PreferredLifetime;
        public byte PrefixLength, SkipAsSource;
        public uint DuplicateState, ScopeId;
        public long Created;

        public readonly IPAddress IPv4Address => new((uint)(AddressPart1 >> 32));
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ConnectionRow // MIB_TCPROW_OWNER_PID
    {
        public uint State, FromAddress, FromPort, ToAddress, ToPort, ProgramId;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct ConnectivityHint // NL_NETWORK_CONNECTIVITY_HINT
    {
        public int Level, Cost;
        public byte ApproachingDataLimit, OverDataLimit, Roaming;

        public readonly bool NeedsSignIn => Level == 4;
        public readonly bool IsMetered => Cost is 2 or 3;
    }

    public static List<InterfaceRow> Interfaces() => ReadTable<InterfaceRow>((out nint table) => GetIfTable2(out table));

    public static List<RouteRow> Routes() => ReadTable<RouteRow>((out nint table) => GetIpForwardTable2(IPv4, out table));

    public static List<AddressRow> Addresses() => ReadTable<AddressRow>((out nint table) => GetUnicastIpAddressTable(IPv4, out table));

    /// <summary>Every open IPv4 connection with its program. Empty when Windows does not say.</summary>
    public static List<OpenConnection> Connections()
    {
        const int tooSmall = 122, open = 5, connectionsWithProgram = 4, rowsStartAt = 4;
        var size = 0;
        var error = GetExtendedTcpTable(0, ref size, false, IPv4, connectionsWithProgram, 0);
        for (var attempt = 0; error == tooSmall && attempt < 5; attempt++) // it can grow between two calls
        {
            var table = Marshal.AllocHGlobal(size);
            try
            {
                error = GetExtendedTcpTable(table, ref size, false, IPv4, connectionsWithProgram, 0);
                if (error != 0) continue;
                var row = Marshal.SizeOf<ConnectionRow>();
                return [.. Enumerable.Range(0, Marshal.ReadInt32(table)).Select(i => Marshal.PtrToStructure<ConnectionRow>(table + rowsStartAt + i * row))
                    .Where(r => r.State == open).Select(r => new OpenConnection((int)r.ProgramId, EndPoint(r.FromAddress, r.FromPort), EndPoint(r.ToAddress, r.ToPort)))];
            }
            finally
            {
                Marshal.FreeHGlobal(table);
            }
        }

        return [];

        static IPEndPoint EndPoint(uint address, uint port) => new(address, (ushort)IPAddress.NetworkToHostOrder((short)port));
    }

    public static ConnectivityHint Hint(uint index) => GetNetworkConnectivityHintForInterface(index, out var hint) == 0 ? hint : default;

    private delegate int TableReader(out nint table);

    private static List<T> ReadTable<T>(TableReader read) where T : struct
    {
        var error = read(out var table);
        if (error != 0) throw new System.ComponentModel.Win32Exception(error);
        try
        {
            var size = Marshal.SizeOf<T>();
            return [.. Enumerable.Range(0, Marshal.ReadInt32(table)).Select(i => Marshal.PtrToStructure<T>(table + RowsStartAt + i * size))];
        }
        finally
        {
            FreeMibTable(table);
        }
    }

    [DllImport("iphlpapi.dll")] private static extern int GetIfTable2(out nint table);
    [DllImport("iphlpapi.dll")] private static extern int GetIpForwardTable2(ushort family, out nint table);
    [DllImport("iphlpapi.dll")] private static extern int GetUnicastIpAddressTable(ushort family, out nint table);
    [DllImport("iphlpapi.dll")] private static extern int GetNetworkConnectivityHintForInterface(uint index, out ConnectivityHint hint);
    [DllImport("iphlpapi.dll")] private static extern int GetExtendedTcpTable(nint table, ref int size, bool sorted, int family, int kind, int reserved);
    [DllImport("iphlpapi.dll")] private static extern void FreeMibTable(nint table);
}
