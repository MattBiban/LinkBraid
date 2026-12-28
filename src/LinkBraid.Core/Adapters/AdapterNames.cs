namespace LinkBraid.Core.Adapters;

/// <summary>Chooses the name shown for each adapter.</summary>
public static class AdapterNames
{
    public static Dictionary<Guid, string> For(IEnumerable<Adapter> adapters, IReadOnlyDictionary<Guid, string> myNames)
    {
        var names = new Dictionary<Guid, string>();
        var used = new HashSet<string>(StringComparer.CurrentCultureIgnoreCase);
        foreach (var adapter in adapters.OrderBy(a => a.Index))
        {
            if (myNames.TryGetValue(adapter.Id, out var mine))
            {
                names[adapter.Id] = mine;
                continue;
            }

            var name = Automatic(adapter);
            for (var number = 2; !used.Add(name); number++) name = $"{Automatic(adapter)} {number}";
            names[adapter.Id] = name;
        }

        return names;
    }

    private static string Automatic(Adapter adapter) => adapter switch
    {
        { Kind: AdapterKind.Phone } => "Phone (USB)",
        { Kind: AdapterKind.Modem, IsUsb: true } => "Modem (USB)",
        { Kind: AdapterKind.Modem } => "Mobile broadband",
        { Kind: AdapterKind.UsbEthernet } => "Ethernet adapter (USB)",
        { Kind: AdapterKind.WiFi, IsUsb: true } => "WiFi stick (USB)",
        _ => adapter.WindowsName,
    };
}
