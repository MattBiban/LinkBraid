using LinkBraid.Core.Restoring;

namespace LinkBraid.Tests;

public sealed class SystemProxySwitchTests : IDisposable
{
    private static readonly ProxyState Office = new(7, "proxy.office:8080", "*.office", "http://office/proxy.pac");

    private readonly string _folder = Directory.CreateTempSubdirectory("Matty's LinkBraid ").FullName;
    private readonly FakeSystemProxy _windows = new();

    public void Dispose() => Directory.Delete(_folder, true);

    private SystemProxySwitch Switch() => new(_windows, new RestoreFile(Path.Combine(_folder, "restore.json")));

    [Fact]
    public void Turning_on_points_Windows_at_the_proxy_and_leaves_the_home_network_out()
    {
        Switch().TurnOn(18080);
        Assert.Equal("127.0.0.1:18080", _windows.State.Server);
        Assert.Equal(3, _windows.State.Flags);
        Assert.Null(_windows.State.AutoConfigUrl);
        foreach (var part in new[] { "<local>", "localhost", "127.*", "10.*", "192.168.*", "172.16.*", "172.31.*" }) Assert.Contains(part, _windows.State.Bypass!.Split(';'));
    }

    [Fact]
    public void Turning_off_puts_back_exactly_what_was_there()
    {
        _windows.State = Office;
        var proxy = Switch();
        proxy.TurnOn(18080);
        proxy.TurnOff();
        Assert.Equal(Office, _windows.State);
        Assert.False(File.Exists(Path.Combine(_folder, "restore.json")));
    }

    [Fact]
    public void The_old_setting_is_saved_before_the_change()
    {
        _windows.State = Office;
        Switch().TurnOn(18080);
        Assert.Equal(Office, new RestoreFile(Path.Combine(_folder, "restore.json")).Read().Proxy);
    }

    [Fact]
    public void After_a_crash_the_next_start_restores_the_old_setting()
    {
        _windows.State = Office;
        Switch().TurnOn(18080); // and the app disappears here
        Switch().TurnOff();
        Assert.Equal(Office, _windows.State);
    }

    [Fact]
    public void Turning_on_twice_keeps_the_real_old_setting()
    {
        _windows.State = Office;
        Switch().TurnOn(18080);
        Switch().TurnOn(18081);
        Assert.Equal("127.0.0.1:18081", _windows.State.Server);
        Switch().TurnOff();
        Assert.Equal(Office, _windows.State);
    }

    [Fact]
    public void A_setting_that_another_program_made_meanwhile_is_left_alone()
    {
        Switch().TurnOn(18080);
        _windows.State = Office;
        Switch().TurnOff();
        Assert.Equal(Office, _windows.State);
        Assert.False(File.Exists(Path.Combine(_folder, "restore.json")));
    }

    [Fact]
    public void Turning_off_without_anything_saved_changes_nothing()
    {
        _windows.State = Office;
        Switch().TurnOff();
        Assert.Equal(Office, _windows.State);
    }

    [Fact]
    public void Turning_off_the_proxy_keeps_the_saved_metrics()
    {
        var file = new RestoreFile(Path.Combine(_folder, "restore.json"));
        file.Update(d => d with { Metrics = [new SavedMetric(Sample.Id(1), 5, true, 25)] });
        var proxy = Switch();
        proxy.TurnOn(18080);
        proxy.TurnOff();
        Assert.Equal([new SavedMetric(Sample.Id(1), 5, true, 25)], file.Read().Metrics);
    }

    [Fact]
    public void Windows_own_setting_can_be_read() => Assert.True(new WindowsProxy().Read().Flags > 0);

    /// <summary>The first run on a PC: nothing has been saved, so the folder is not there either.</summary>
    [Fact]
    public void Having_nothing_to_restore_is_fine_when_the_folder_does_not_exist_yet()
    {
        var folder = Path.Combine(Path.GetTempPath(), $"LinkBraid {Guid.NewGuid()}");
        new RestoreFile(Path.Combine(folder, "restore.json")).Update(d => d with { Metrics = [] });
        Assert.False(Directory.Exists(folder));
    }
}
