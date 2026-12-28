using System.Runtime.InteropServices;

namespace LinkBraid.Core.Windows;

/// <summary>Asks Windows for the name of the network each adapter is connected to, such as the WiFi name.</summary>
internal static class NetworkNames
{
    public static Dictionary<Guid, string> Read()
    {
        var names = new Dictionary<Guid, string>();
        try
        {
            var manager = (INetworkListManager)new NetworkListManager();
            var connections = manager.GetNetworkConnections();
            while (connections.Next(1, out var connection, out var count) == 0 && count == 1)
                names[connection.GetAdapterId()] = connection.GetNetwork().GetName();
        }
        catch (Exception e) when (e is COMException or InvalidCastException)
        {
            // The name is only a label, so the app carries on without it.
        }

        return names;
    }

    [ComImport, Guid("DCB00C01-570F-4A9B-8D69-199FDBA5723B")]
    private class NetworkListManager;

    // Only the methods up to the last one used are declared. Their order is fixed by Windows.
    [ComImport, Guid("DCB00000-570F-4A9B-8D69-199FDBA5723B"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
    private interface INetworkListManager
    {
        [return: MarshalAs(UnmanagedType.IUnknown)] object GetNetworks(int flags);
        INetwork GetNetwork(Guid id);
        IEnumNetworkConnections GetNetworkConnections();
    }

    [ComImport, Guid("DCB00006-570F-4A9B-8D69-199FDBA5723B"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
    private interface IEnumNetworkConnections
    {
        [return: MarshalAs(UnmanagedType.IUnknown)] object NewEnum();
        [PreserveSig] int Next(uint wanted, out INetworkConnection connection, out uint fetched);
    }

    [ComImport, Guid("DCB00005-570F-4A9B-8D69-199FDBA5723B"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
    private interface INetworkConnection
    {
        INetwork GetNetwork();
        [return: MarshalAs(UnmanagedType.VariantBool)] bool IsConnectedToInternet();
        [return: MarshalAs(UnmanagedType.VariantBool)] bool IsConnected();
        int GetConnectivity();
        Guid GetConnectionId();
        Guid GetAdapterId();
    }

    [ComImport, Guid("DCB00002-570F-4A9B-8D69-199FDBA5723B"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
    private interface INetwork
    {
        [return: MarshalAs(UnmanagedType.BStr)] string GetName();
    }
}
