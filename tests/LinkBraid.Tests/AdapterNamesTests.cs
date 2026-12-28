using LinkBraid.Core.Adapters;

namespace LinkBraid.Tests;

public class AdapterNamesTests
{
    private static readonly Dictionary<Guid, string> NoNames = [];

    [Theory]
    [InlineData(AdapterKind.Phone, true, "Phone (USB)")]
    [InlineData(AdapterKind.Modem, true, "Modem (USB)")]
    [InlineData(AdapterKind.Modem, false, "Mobile broadband")]
    [InlineData(AdapterKind.UsbEthernet, true, "Ethernet adapter (USB)")]
    [InlineData(AdapterKind.WiFi, true, "WiFi stick (USB)")]
    [InlineData(AdapterKind.Ethernet, false, "Ethernet 3")]
    public void Usb_connections_are_named_by_what_they_are(AdapterKind kind, bool usb, string expected)
    {
        var adapter = Sample.Adapter(1, kind, "Ethernet 3") with { IsUsb = usb };
        Assert.Equal(expected, AdapterNames.For([adapter], NoNames)[adapter.Id]);
    }

    [Fact]
    public void Two_phones_get_different_names()
    {
        var names = AdapterNames.For(
            [Sample.Adapter(1, AdapterKind.Phone) with { IsUsb = true }, Sample.Adapter(2, AdapterKind.Phone) with { IsUsb = true }], NoNames);
        Assert.Equal(["Phone (USB)", "Phone (USB) 2"], names.Values.Order());
    }

    [Fact]
    public void My_own_name_wins()
    {
        var adapter = Sample.Adapter(1, AdapterKind.Phone);
        Assert.Equal("Sara's phone", AdapterNames.For([adapter], new Dictionary<Guid, string> { [adapter.Id] = "Sara's phone" })[adapter.Id]);
    }
}
