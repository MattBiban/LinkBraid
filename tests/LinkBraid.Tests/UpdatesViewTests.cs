using System.Net;
using LinkBraid.App;
using LinkBraid.Core;
using LinkBraid.Core.Updating;

namespace LinkBraid.Tests;

/// <summary>What the two windows say and offer about updates, and the choice between dark and light.</summary>
public sealed class UpdatesViewTests : HttpMessageHandler
{
    private const string Newer = """
        {"tag_name":"v1.3.0","assets":[{"name":"LinkBraid-Setup.exe","size":3,"browser_download_url":"https://github.com/MattBiban/LinkBraid/releases/download/v1.3.0/LinkBraid-Setup.exe",
        "digest":"sha256:039058c6f2c0cb492c533b0a4d14ef77cc0f78abccced5287d84a1a2011cfb81"}]}
        """;

    private readonly string _folder = Directory.CreateTempSubdirectory("LinkBraid ").FullName;
    private readonly SettingsStore _settings;
    private readonly List<string> _questions = [], _pages = [];
    private readonly TaskCompletionSource<int> _setupEnds = new();
    private int _setups;
    private bool _yes = true, _disturbs;
    private string? _answer = Newer;

    public UpdatesViewTests() => _settings = new(Path.Combine(_folder, "settings.json"));

    protected override void Dispose(bool disposing)
    {
        Directory.Delete(_folder, true);
        base.Dispose(disposing);
    }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel) => _answer is null
        ? throw new HttpRequestException()
        : Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = request.RequestUri!.Host == "github.com" ? new ByteArrayContent([1, 2, 3]) : new StringContent(_answer) });

    private UpdatesViewModel Updates(bool isInstalled = true)
    {
        var updater = new Updater(Path.Combine(_folder, "update"), this)
        {
            Current = new(1, 2, 0),
            IsInstalled = isInstalled,
            RunSetup = _ =>
            {
                _setups++;
                return _setupEnds.Task;
            },
        };
        return new(updater, _settings)
        {
            Disturbs = () => _disturbs,
            Confirm = question =>
            {
                _questions.Add(question);
                return _yes;
            },
            OpenPage = _pages.Add,
        };
    }

    [Fact]
    public async Task Shows_the_version_and_looks_when_asked()
    {
        var updates = Updates();
        Assert.Equal("LinkBraid 1.2.0", updates.Version);
        Assert.Equal("", updates.Status);
        Assert.Equal("Look for an update", updates.ActionText);
        _answer = Newer.Replace("1.3.0", "1.2.0");
        await updates.ActCommand.ExecuteAsync(null);
        Assert.Equal("This is the newest version.", updates.Status);
        Assert.Null(updates.Notice);
    }

    [Fact]
    public async Task An_update_is_offered_in_the_main_window_and_installed_with_one_click()
    {
        var updates = Updates();
        var view = new MainViewModel(_settings, _ => true) { Updates = updates };
        view.Show(new EngineState());
        await updates.ActCommand.ExecuteAsync(null);
        var message = Assert.Single(view.Messages);
        Assert.Equal("LinkBraid 1.3.0 is out. You have 1.2.0.", message.Text);
        Assert.Equal("Update now", message.ActionText);

        message.Action!.Execute(null);
        await Task.Delay(300);
        Assert.Equal(1, _setups);
        Assert.Empty(_questions);
        Assert.StartsWith("Installing LinkBraid 1.3.0", Assert.Single(view.Messages).Text);
        Assert.Null(view.Messages[0].ActionText);
        Assert.False(updates.ActCommand.CanExecute(null));
    }

    [Fact]
    public async Task A_dismissed_update_stays_away_but_other_messages_do_not()
    {
        var updates = Updates();
        var view = new MainViewModel(_settings, _ => true) { Updates = updates };
        await updates.ActCommand.ExecuteAsync(null);
        view.Messages[0].Dismiss.Execute(null);
        view.Show(new EngineState { Notices = [new("a", NoticeKind.Warning, "A warning")] });
        Assert.Equal("A warning", Assert.Single(view.Messages).Text);
        view.Show(new EngineState());
        Assert.Empty(view.Messages);
    }

    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 0)]
    public async Task Asks_first_while_Combine_or_Gaming_mode_is_on(bool yes, int setups)
    {
        (_disturbs, _yes) = (true, yes);
        var updates = Updates();
        await updates.ActCommand.ExecuteAsync(null);
        _ = updates.ActCommand.ExecuteAsync(null);
        await Task.Delay(300);
        Assert.Single(_questions);
        Assert.Equal(setups, _setups);
    }

    [Fact]
    public async Task A_copy_that_was_not_installed_opens_the_page_of_the_update()
    {
        var updates = Updates(isInstalled: false);
        await updates.ActCommand.ExecuteAsync(null);
        Assert.Equal("Open download page", updates.ActionText);
        await updates.ActCommand.ExecuteAsync(null);
        Assert.Equal("https://github.com/MattBiban/LinkBraid/releases/tag/v1.3.0", Assert.Single(_pages));
        Assert.Equal(0, _setups);
    }

    [Fact]
    public async Task No_answer_is_told_only_where_it_was_asked()
    {
        _answer = null;
        var updates = Updates();
        await updates.ActCommand.ExecuteAsync(null);
        Assert.Contains("GitHub", updates.Status);
        Assert.Equal("Look for an update", updates.ActionText);
        Assert.Null(updates.Notice);
    }

    [Fact]
    public void Looking_by_itself_is_on_until_it_is_switched_off()
    {
        var updates = Updates();
        Assert.True(updates.LooksByItself);
        updates.LooksByItself = false;
        Assert.False(new SettingsStore(Path.Combine(_folder, "settings.json")).Current.LookForUpdates);
    }

    [Fact]
    public void The_look_follows_Windows_until_another_one_is_chosen()
    {
        var view = new SettingsViewModel(_settings, _ => Task.FromResult(""));
        Assert.Equal(Look.LikeWindows, view.Look);
        view.Look = Look.Light;
        Assert.Equal(Look.Light, new SettingsStore(Path.Combine(_folder, "settings.json")).Current.Look);
    }
}
