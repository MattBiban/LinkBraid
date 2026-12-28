using System.Net;
using System.Net.Sockets;
using LinkBraid.Core;
using LinkBraid.Core.Health;
using LinkBraid.Core.MainConnection;
using LinkBraid.Core.Windows;

namespace LinkBraid.Tests;

public class LeftBehindTests
{
    private const int Game = 100, Launcher = 200, LinkBraid = 300;
    private readonly List<OpenConnection> _open = [];
    private readonly Dictionary<IPEndPoint, int> _carried = [];
    private Line[] _lines = Lines(2);

    private static Line[] Lines(int count) =>
        [.. Enumerable.Range(1, count).Select(n => new Line { Adapter = Sample.Adapter(n), Name = $"Line {n}", State = LineState.Online, IsUsable = true })];

    private void Open(int program, string from, string to) => _open.Add(new(program, IPEndPoint.Parse(from), IPEndPoint.Parse(to)));

    private IEnumerable<string> Find(int main = 1) =>
        LeftBehind.Find(_open, _lines, Sample.Id(main), _carried, id => id switch { Game => "Game", LinkBraid => "LinkBraid", _ => null }).Select(f => $"{f.Program} on {f.Line.Name}");

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void A_game_on_any_other_line_is_named_once(int count)
    {
        _lines = Lines(count);
        Open(Game, $"10.0.0.{count}:50000", "37.244.0.1:3724");
        Open(Game, $"10.0.0.{count}:50001", "37.244.0.2:3724");
        Assert.Equal([$"Game on Line {count}"], Find());
        Assert.Empty(Find(main: count));
    }

    [Fact]
    public void Websites_home_devices_and_programs_without_a_window_are_left_out()
    {
        Open(Game, "10.0.0.2:50000", "37.244.0.1:443");
        Open(Game, "10.0.0.2:50001", "192.168.1.20:9100");
        Open(Launcher, "10.0.0.2:50002", "37.244.0.1:1119");
        Assert.Empty(Find());
    }

    [Fact]
    public void Behind_the_proxy_the_game_is_named_and_not_LinkBraid()
    {
        Open(Game, "127.0.0.1:61000", "127.0.0.1:47810");
        Open(LinkBraid, "127.0.0.1:47810", "127.0.0.1:61000");
        Open(LinkBraid, "10.0.0.2:50000", "37.244.0.1:3724");
        _carried[IPEndPoint.Parse("10.0.0.2:50000")] = 61000;
        Assert.Equal(["Game on Line 2"], Find());
        _open.RemoveAt(0); // the game has just closed
        Assert.Empty(Find());
    }

    [Fact]
    public async Task Windows_lists_an_open_connection_with_its_program()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        using var client = new TcpClient(AddressFamily.InterNetwork);
        await client.ConnectAsync((IPEndPoint)listener.LocalEndpoint);
        Assert.Contains(new OpenConnection(Environment.ProcessId, (IPEndPoint)client.Client.LocalEndPoint!, (IPEndPoint)listener.LocalEndpoint), new OpenPrograms().Read());
    }

    [Fact]
    public void A_program_is_a_game_when_Windows_lists_exactly_that_program()
    {
        var here = Environment.ProcessPath!;
        Assert.True(new OpenPrograms(() => [@"C:\Other\Game.exe", here.ToUpperInvariant()]).IsGame(Environment.ProcessId));
        Assert.False(new OpenPrograms(() => [@"C:\Other\" + Path.GetFileName(here)]).IsGame(Environment.ProcessId));
        Assert.False(new OpenPrograms(() => [here]).IsGame(int.MaxValue - 3)); // it has just closed
    }

    [Fact]
    public void Reading_the_games_that_Windows_knows_gives_full_paths() => Assert.All(KnownGames.Read(), path => Assert.True(Path.IsPathFullyQualified(path)));

    [Fact]
    public void A_program_that_has_closed_has_no_name() => Assert.Null(new OpenPrograms().NameOf(int.MaxValue - 3));
}
