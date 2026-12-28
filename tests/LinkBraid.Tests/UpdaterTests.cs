using System.Net;
using System.Security.Cryptography;
using LinkBraid.Core.Updating;

namespace LinkBraid.Tests;

/// <summary>GitHub is played by this class, so nothing here goes online.</summary>
public sealed class UpdaterTests : HttpMessageHandler
{
    private const string Setup = "https://github.com/MattBiban/LinkBraid/releases/download/v1.3.0/LinkBraid-Setup.exe";
    private static readonly byte[] File130 = [.. Enumerable.Range(0, 200_000).Select(i => (byte)i)];

    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"Matty's LinkBraid {Guid.NewGuid()}");
    private readonly List<string> _asked = [];
    private readonly List<byte[]> _started = [];
    private string? _release = Release("v1.3.0");
    private byte[] _sent = File130;
    private int _exitCode;

    private static string Release(string tag, string url = Setup, string? hash = null, long? size = null) => $$"""
        {"tag_name":"{{tag}}","assets":[
          {"name":"notes.txt","size":1,"browser_download_url":"https://example.com/notes.txt","digest":null},
          {"name":"LinkBraid-Setup.exe","size":{{size ?? File130.Length}},"browser_download_url":"{{url}}","digest":"{{hash ?? "sha256:" + Convert.ToHexStringLower(SHA256.HashData(File130))}}"}]}
        """;

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
    {
        _asked.Add(request.RequestUri!.ToString());
        if (_release is null) throw new HttpRequestException("No internet");
        var isFile = request.RequestUri.Host == "github.com";
        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = isFile ? new ByteArrayContent(_sent) : new StringContent(_release) });
    }

    protected override void Dispose(bool disposing)
    {
        if (Directory.Exists(_folder)) Directory.Delete(_folder, true);
        base.Dispose(disposing);
    }

    private Updater Updater(bool isInstalled = true) => new(_folder, this)
    {
        Current = new(1, 2, 0),
        IsInstalled = isInstalled,
        RunSetup = file =>
        {
            _started.Add(File.ReadAllBytes(file));
            return Task.FromResult(_exitCode);
        },
    };

    private string[] Downloaded => Directory.Exists(_folder) ? Directory.GetFiles(_folder, "*", SearchOption.AllDirectories) : [];

    [Fact]
    public async Task Finds_a_newer_version()
    {
        var updater = Updater();
        await updater.LookAsync();
        Assert.Equal(new UpdateState(UpdateStep.Found, new(1, 3, 0)), updater.State);
        Assert.True(updater.CanInstall);
        Assert.Equal(["https://api.github.com/repos/MattBiban/LinkBraid/releases/latest"], _asked);
    }

    [Theory]
    [InlineData("v1.2.0")]
    [InlineData("v1.1.9")]
    public async Task The_same_or_an_older_version_is_no_update(string tag)
    {
        _release = Release(tag);
        var updater = Updater();
        await updater.LookAsync();
        Assert.Equal(UpdateStep.IsNewest, updater.State.Step);
        Assert.False(updater.CanInstall);
    }

    [Fact]
    public async Task Installs_exactly_the_file_GitHub_lists()
    {
        var updater = Updater();
        await updater.LookAsync();
        await updater.InstallAsync();
        Assert.Equal(File130, Assert.Single(_started));
    }

    [Fact]
    public async Task A_damaged_download_is_never_started()
    {
        _sent = [.. File130.Reverse()];
        var updater = Updater();
        await updater.LookAsync();
        await updater.InstallAsync();
        Assert.Empty(_started);
        Assert.Empty(Downloaded);
        Assert.Equal(UpdateStep.Found, updater.State.Step);
        Assert.Contains("damaged", updater.State.Problem);
    }

    [Fact]
    public async Task A_download_larger_than_listed_is_never_started()
    {
        _release = Release("v1.3.0", size: 1000);
        var updater = Updater();
        await updater.LookAsync();
        await updater.InstallAsync();
        Assert.Empty(_started);
        Assert.Empty(Downloaded);
    }

    [Theory]
    [InlineData("https://example.com/LinkBraid-Setup.exe", null)]
    [InlineData("http://github.com/MattBiban/LinkBraid/releases/download/v1.3.0/LinkBraid-Setup.exe", null)]
    [InlineData(Setup, "")]
    [InlineData(Setup, "sha256:123")]
    public async Task A_file_from_elsewhere_or_without_a_checksum_can_only_be_fetched_by_hand(string url, string? hash)
    {
        _release = Release("v1.3.0", url, hash);
        var updater = Updater();
        await updater.LookAsync();
        Assert.Equal(UpdateStep.Found, updater.State.Step);
        Assert.False(updater.CanInstall);
        await updater.InstallAsync();
        Assert.Single(_asked);
        Assert.Empty(_started);
    }

    [Fact]
    public async Task A_copy_that_was_not_installed_is_not_replaced()
    {
        var updater = Updater(isInstalled: false);
        await updater.LookAsync();
        Assert.Equal(UpdateStep.Found, updater.State.Step);
        Assert.False(updater.CanInstall);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("not json")]
    [InlineData("{}")]
    [InlineData("""{"tag_name":"v9.9.9-beta","assets":[]}""")]
    public async Task Says_so_when_GitHub_gives_no_useful_answer(string? answer)
    {
        _release = answer;
        var updater = Updater();
        await updater.LookAsync();
        Assert.Equal(UpdateStep.Failed, updater.State.Step);
        Assert.NotEmpty(updater.State.Problem);
    }

    [Fact]
    public async Task A_setup_that_gives_up_is_told_and_can_be_tried_again()
    {
        _exitCode = 7;
        var updater = Updater();
        await updater.LookAsync();
        await updater.InstallAsync();
        Assert.Equal(UpdateStep.Found, updater.State.Step);
        Assert.Contains("7", updater.State.Problem);
        Assert.True(updater.CanInstall);
    }

    [Fact]
    public async Task Removes_the_setup_once_it_has_done_its_work()
    {
        var updater = Updater();
        await updater.LookAsync();
        await updater.InstallAsync();
        Assert.Single(Downloaded);
        _release = Release("v1.2.0");
        await Updater().LookAsync();
        Assert.Empty(Downloaded);
    }

    [Fact]
    public async Task Looks_by_itself_soon_after_the_start_and_then_once_a_day()
    {
        var updater = Updater();
        await updater.TickAsync(TimeSpan.FromSeconds(5), true);
        Assert.Empty(_asked);
        await updater.TickAsync(TimeSpan.FromSeconds(30), true);
        Assert.Single(_asked);
        await updater.TickAsync(TimeSpan.FromHours(23), true);
        Assert.Single(_asked);
        await updater.TickAsync(TimeSpan.FromHours(25), true);
        Assert.Equal(2, _asked.Count);
    }

    [Fact]
    public async Task Without_an_answer_it_stays_quiet_and_tries_again_after_an_hour()
    {
        _release = null;
        var updater = Updater();
        await updater.TickAsync(TimeSpan.FromMinutes(1), true);
        Assert.Equal(new UpdateState(), updater.State);
        await updater.TickAsync(TimeSpan.FromMinutes(30), true);
        Assert.Single(_asked);
        await updater.TickAsync(TimeSpan.FromMinutes(62), true);
        Assert.Equal(2, _asked.Count);
    }

    [Fact]
    public async Task Never_looks_by_itself_when_switched_off_or_not_installed()
    {
        await Updater().TickAsync(TimeSpan.FromDays(2), false);
        await Updater(isInstalled: false).TickAsync(TimeSpan.FromDays(2), true);
        Assert.Empty(_asked);
    }
}
