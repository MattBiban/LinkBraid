using System.Net.NetworkInformation;
using System.Net.Sockets;
using LinkBraid.Core.Adapters;

namespace LinkBraid.Tests;

/// <summary>Reads the real adapters of the PC the tests run on. Changes nothing.</summary>
public class WindowsAdapterSourceTests
{
    [Fact]
    public async Task Finds_every_adapter_dotnet_knows_about_with_the_same_state_and_address()
    {
        // The two readings are a moment apart, so they can differ while a cable or WiFi is just connecting.
        for (var tries = 1; ; tries++)
        {
            try
            {
                CompareWithDotnet();
                return;
            }
            catch (Exception) when (tries < 10)
            {
                await Task.Delay(500);
            }
        }
    }

    private static void CompareWithDotnet()
    {
        var found = new WindowsAdapterSource().Read().ToDictionary(a => a.Id);
        foreach (var expected in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (expected.NetworkInterfaceType == NetworkInterfaceType.Loopback || IsFilterEntry(expected)) continue;
            var adapter = found[Guid.Parse(expected.Id)];
            Assert.Equal(expected.Name, adapter.WindowsName);
            Assert.Equal(expected.OperationalStatus == OperationalStatus.Up, adapter.State == AdapterState.Connected);
            var gateway = expected.GetIPProperties().GatewayAddresses.FirstOrDefault(g => g.Address.AddressFamily == AddressFamily.InterNetwork)?.Address;
            Assert.Equal(gateway, adapter.Gateway);
            if (gateway is null || adapter.State != AdapterState.Connected) continue; // WiFi keeps its old gateway for a while after it drops
            Assert.True(adapter.CanHaveInternet);
            Assert.Contains(adapter.Address, expected.GetIPProperties().UnicastAddresses.Select(u => u.Address));
        }
    }

    [Fact]
    public async Task A_slow_answer_about_network_names_never_holds_up_the_readings()
    {
        using var asked = new ManualResetEventSlim();
        using var answer = new ManualResetEventSlim();
        var lookups = 0;
        var source = new WindowsAdapterSource(() =>
        {
            Interlocked.Increment(ref lookups);
            asked.Set();
            answer.Wait(TimeSpan.FromSeconds(10));
            return NetworkInterface.GetAllNetworkInterfaces().ToDictionary(n => Guid.Parse(n.Id), _ => "Home");
        });

        source.Read();
        Assert.True(asked.Wait(TimeSpan.FromSeconds(5))); // a busy PC can take a moment to start it

        var reading = Task.Run(() => Enumerable.Range(0, 12).Select(_ => source.Read()).Last());
        Assert.Same(reading, await Task.WhenAny(reading, Task.Delay(TimeSpan.FromSeconds(5))));
        Assert.All(await reading, a => Assert.Null(a.NetworkName));
        Assert.Equal(1, lookups); // the next one waits for this one

        answer.Set();
        for (var i = 0; i < 100 && source.Read().All(a => a.NetworkName is null); i++) await Task.Delay(20);
        Assert.Contains(source.Read(), a => a.NetworkName == "Home");
    }

    /// <summary>Windows adds entries such as "Wi-Fi-QoS Packet Scheduler-0000" that are not adapters.</summary>
    private static bool IsFilterEntry(NetworkInterface entry) => entry.Name.EndsWith("-0000");
}
