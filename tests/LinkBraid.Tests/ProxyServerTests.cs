using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using LinkBraid.Core.Combining;

namespace LinkBraid.Tests;

/// <summary>Runs the real proxy against a local server. The addresses 127.0.0.2, 127.0.0.3 and so on stand in for adapters.</summary>
public sealed class ProxyServerTests : IAsyncLifetime
{
    private readonly TestServer _server = new();
    private readonly AdapterChooser _chooser = new();
    private readonly ThisIsAGame _programs = new();
    private bool _treatAsLocal, _treatAsWeb;
    private ProxyServer _proxy = null!;

    public Task InitializeAsync()
    {
        _proxy = new ProxyServer(_chooser, new Connector(_chooser)
        {
            Resolve = (host, _) => host.EndsWith(".test") ? Task.FromResult<IPAddress[]>([IPAddress.Loopback]) : throw new SocketException((int)SocketError.HostNotFound),
            IsLocal = _ => _treatAsLocal,
            IsWeb = _ => _treatAsWeb,
        }) { Programs = _programs };
        _proxy.Start(0);
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        await _proxy.DisposeAsync();
        _server.Dispose();
    }

    private static MergeLine Line(int number, bool healthy = true) => new(Sample.Id(number), IPAddress.Parse($"127.0.0.{number + 1}"), 0, healthy, 0, 0);

    private void Lines(int count) => _chooser.Lines = [.. Enumerable.Range(1, count).Select(n => Line(n))];

    private HttpClient Browser(string scheme = "http") => new(new SocketsHttpHandler { Proxy = new WebProxy($"{scheme}://127.0.0.1:{_proxy.Port}") }) { Timeout = TimeSpan.FromSeconds(10) };

    private async Task<NetworkStream> Raw(string send)
    {
        var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, _proxy.Port);
        var stream = client.GetStream();
        stream.ReadTimeout = 5000;
        await stream.WriteAsync(Encoding.ASCII.GetBytes(send));
        return stream;
    }

    private static async Task<string> ReadText(Stream stream, int count = 4096)
    {
        using var limit = new CancellationTokenSource(5000);
        var buffer = new byte[count];
        return Encoding.ASCII.GetString(buffer, 0, await stream.ReadAsync(buffer, limit.Token));
    }

    private async Task<NetworkStream> Tunnel(string host)
    {
        var stream = await Raw($"CONNECT {host}:{_server.Port} HTTP/1.1\r\nHost: {host}\r\n\r\n");
        Assert.StartsWith("HTTP/1.1 200", await ReadText(stream));
        return stream;
    }

    [Fact]
    public async Task Browsing_and_stopping_never_wait_for_the_window()
    {
        Lines(1);
        await _proxy.DisposeAsync();
        _proxy = new ProxyServer(_chooser, new Connector(_chooser) { Resolve = (_, _) => Task.FromResult<IPAddress[]>([IPAddress.Loopback]), IsLocal = _ => false });
        BusyWindow.Run(() =>
        {
            _proxy.Start(0); // what turning Combine on in the window does
            return true;
        });
        using var browser = Browser();
        browser.Timeout = TimeSpan.FromSeconds(3);
        Assert.StartsWith("GET /page", await browser.GetStringAsync($"http://site.test:{_server.Port}/page"));
        await _proxy.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(3));
    }

    [Theory]
    [InlineData("http")]
    [InlineData("socks5")]
    public async Task A_web_page_loads_through_a_chosen_line(string scheme)
    {
        Lines(1);
        using var browser = Browser(scheme);
        var page = await browser.GetStringAsync($"http://site.test:{_server.Port}/page?a=1");
        Assert.StartsWith("GET /page?a=1 HTTP/1.1", page);
        Assert.DoesNotContain("Proxy-", page);
        Assert.Equal(["127.0.0.2"], _server.Sources.Distinct());
    }

    [Fact]
    public async Task A_form_is_sent_with_its_content()
    {
        Lines(1);
        using var browser = Browser();
        var answer = await browser.PostAsync($"http://site.test:{_server.Port}/form", new StringContent("name=value"));
        Assert.EndsWith("name=value", await answer.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task A_tunnel_carries_bytes_both_ways_unchanged()
    {
        Lines(1);
        await using var tunnel = await Tunnel("secure.test");
        await tunnel.WriteAsync("ECHO"u8.ToArray());
        var sent = RandomNumberGenerator.GetBytes(3_000_000);
        var writing = tunnel.WriteAsync(sent).AsTask();
        var received = new byte[sent.Length];
        await tunnel.ReadExactlyAsync(received).AsTask().WaitAsync(TimeSpan.FromSeconds(10));
        await writing;
        Assert.Equal(sent, received);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public async Task A_game_that_logs_in_through_the_proxy_stays_on_the_main_line_in_Gaming_mode(int count)
    {
        Lines(count);
        _chooser.Main = _chooser.KeepClear = Sample.Id(1);
        for (var i = 0; i < count * 2; i++) await using (await Tunnel("game.test")) { }
        await _server.Noted(count * 2);
        Assert.Equal(["127.0.0.2"], _server.Sources.Distinct());
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public async Task Everything_a_game_does_stays_on_the_main_line_even_what_looks_like_a_web_page(int count)
    {
        _treatAsWeb = _programs.IsOn = true;
        Lines(count);
        _chooser.Main = _chooser.KeepClear = Sample.Id(1);
        for (var i = 0; i < count * 2; i++) await using (await Tunnel($"site{i}.test")) { }
        await _server.Noted(count * 2);
        Assert.Equal(["127.0.0.2"], _server.Sources.Distinct());

        _programs.IsOn = false; // the same pages in a browser
        for (var i = 0; i < count * 2; i++) await using (await Tunnel($"site{i}.test")) { }
        await _server.Noted(count * 4);
        Assert.Equal(count * 2, _server.Sources.Count(s => s == "127.0.0.2"));
    }

    [Fact]
    public async Task The_proxy_knows_which_program_a_connection_belongs_to_until_it_closes()
    {
        Lines(1);
        await using (var tunnel = await Tunnel("game.test"))
        {
            var (outgoing, port) = Assert.Single(_proxy.Carried);
            Assert.Equal(("127.0.0.2", ((IPEndPoint)tunnel.Socket.LocalEndPoint!).Port), (outgoing.Address.ToString(), port));
        }

        for (var i = 0; i < 100 && _proxy.Carried.Count > 0; i++) await Task.Delay(20);
        Assert.Empty(_proxy.Carried);
    }

    [Fact]
    public async Task A_game_goes_the_way_Windows_would_send_it_when_the_main_line_is_not_ticked()
    {
        Lines(2);
        _chooser.Main = Sample.Id(9);
        await using (await Tunnel("game.test")) { }
        await _server.Noted(1);
        Assert.Equal(["127.0.0.1"], _server.Sources.Distinct());
    }

    [Theory]
    [InlineData(80, true)]
    [InlineData(443, true)]
    [InlineData(8080, true)]
    [InlineData(3724, false)] // World of Warcraft
    [InlineData(1119, false)] // Battle.net
    [InlineData(27018, false)] // Steam
    public void Only_web_ports_are_shared_across_lines(int port, bool isWeb) => Assert.Equal(isWeb, Connector.IsWebPort(port));

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public async Task Parallel_connections_use_every_line(int count)
    {
        Lines(count);
        using var browser = Browser();
        await Task.WhenAll(Enumerable.Range(0, count * 4).Select(i => browser.GetStringAsync($"http://site{i}.test:{_server.Port}/")));
        Assert.Equal(Enumerable.Range(2, count).Select(n => $"127.0.0.{n}"), _server.Sources.Distinct().Order());
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public async Task When_a_line_drops_only_its_own_connections_close(int count)
    {
        Lines(count);
        var tunnels = new List<(int Line, NetworkStream Stream)>();
        for (var i = 0; i < count * 2; i++)
        {
            var stream = await Tunnel($"site{i}.test");
            await stream.WriteAsync("ECHO"u8.ToArray());
            await stream.WriteAsync("hi"u8.ToArray());
            Assert.Equal("hi", await ReadText(stream));
            tunnels.Add((int.Parse(_server.Sources.Last().Split('.')[3]) - 1, stream));
        }

        _chooser.Lines = [.. Enumerable.Range(1, count).Select(n => Line(n, healthy: n != 1))];
        _proxy.CloseConnectionsOn(Sample.Id(1));

        foreach (var (line, stream) in tunnels)
        {
            if (line == 1)
            {
                await Assert.ThrowsAnyAsync<IOException>(async () =>
                {
                    if (await ReadText(stream) == "") throw new IOException("closed");
                });
            }
            else
            {
                await stream.WriteAsync("still here"u8.ToArray());
                Assert.Equal("still here", await ReadText(stream));
            }
        }

        Assert.Equal(0, _chooser.OpenOn(Sample.Id(1)));
    }

    [Fact]
    public async Task A_line_that_cannot_connect_is_replaced_by_another_once()
    {
        // 192.0.2.1 is not an address of this PC, so opening a connection from it fails at once.
        _chooser.Lines = [new MergeLine(Sample.Id(1), IPAddress.Parse("192.0.2.1"), 0, true, 0, 0), Line(2)];
        using var browser = Browser();
        for (var i = 0; i < 4; i++) await browser.GetStringAsync($"http://site{i}.test:{_server.Port}/");
        Assert.Equal(["127.0.0.3"], _server.Sources.Distinct());
        Assert.Equal(0, _chooser.OpenOn(Sample.Id(1)));
    }

    [Fact]
    public async Task With_no_healthy_line_Windows_decides_so_browsing_never_stops()
    {
        _chooser.Lines = [Line(1, healthy: false)];
        using var browser = Browser();
        await browser.GetStringAsync($"http://site.test:{_server.Port}/");
        Assert.Equal(["127.0.0.1"], _server.Sources);
    }

    [Fact]
    public async Task Home_network_addresses_are_not_sent_out_of_a_chosen_line()
    {
        _treatAsLocal = true;
        Lines(2);
        using var browser = Browser();
        await browser.GetStringAsync($"http://printer.test:{_server.Port}/");
        Assert.Equal(["127.0.0.1"], _server.Sources);
    }

    [Theory]
    [InlineData("127.0.0.1", true)]
    [InlineData("10.1.2.3", true)]
    [InlineData("172.16.0.1", true)]
    [InlineData("172.32.0.1", false)]
    [InlineData("192.168.1.1", true)]
    [InlineData("169.254.1.1", true)]
    [InlineData("100.100.1.1", true)]
    [InlineData("224.0.0.251", true)]
    [InlineData("1.1.1.1", false)]
    [InlineData("100.128.0.1", false)]
    public void Home_network_addresses_are_recognised(string address, bool local) => Assert.Equal(local, Connector.IsHomeAddress(IPAddress.Parse(address)));

    [Theory]
    [InlineData("CONNECT [2606:4700::1111]:443 HTTP/1.1\r\n\r\n", "HTTP/1.1 502", "IPv6")]
    [InlineData("GET http://[::1]/ HTTP/1.1\r\n\r\n", "HTTP/1.1 502", "IPv6")]
    [InlineData("GET /not-for-a-proxy HTTP/1.1\r\n\r\n", "HTTP/1.1 400", "")]
    [InlineData("CONNECT nonsense HTTP/1.1\r\n\r\n", "HTTP/1.1 400", "")]
    [InlineData("CONNECT unknown.example:443 HTTP/1.1\r\n\r\n", "HTTP/1.1 502", "")]
    public async Task What_cannot_be_done_gets_a_clear_answer(string request, string status, string reason)
    {
        Lines(1);
        await using var stream = await Raw(request);
        var answer = await ReadText(stream);
        Assert.StartsWith(status, answer);
        Assert.Contains(reason, answer);
    }

    [Theory]
    [InlineData(new byte[] { 5, 1, 0, 4 }, 8)] // an IPv6 address
    [InlineData(new byte[] { 5, 3, 0, 1 }, 7)] // UDP
    public async Task Socks_refuses_ipv6_and_udp_cleanly(byte[] start, byte code)
    {
        Lines(1);
        await using var stream = await Raw("");
        await stream.WriteAsync(new byte[] { 5, 1, 0 });
        var reply = new byte[2];
        await stream.ReadExactlyAsync(reply);
        Assert.Equal([5, 0], reply);
        await stream.WriteAsync((byte[])[.. start, .. new byte[start[3] == 4 ? 18 : 6]]);
        var answer = new byte[10];
        await stream.ReadExactlyAsync(answer);
        Assert.Equal(code, answer[1]);
    }

    [Fact]
    public async Task The_proxy_refuses_to_connect_to_itself()
    {
        _treatAsLocal = true;
        await using var stream = await Raw($"CONNECT loop.test:{_proxy.Port} HTTP/1.1\r\n\r\n");
        Assert.StartsWith("HTTP/1.1 502", await ReadText(stream));
    }

    [Fact]
    public void It_listens_on_this_pc_only() => Assert.Equal(IPAddress.Loopback, _proxy.Address);

    [Fact]
    public async Task A_taken_port_is_replaced_by_a_free_one()
    {
        await using var second = new ProxyServer(_chooser, new Connector(_chooser));
        second.Start(_proxy.Port);
        Assert.NotEqual(_proxy.Port, second.Port);
    }

    /// <summary>Answers every request with the request itself, or echoes bytes after "ECHO". Remembers who connected.</summary>
    private sealed class TestServer : IDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);

        public TestServer()
        {
            _listener.Start(200);
            _ = Accept();
        }

        public ConcurrentQueue<string> Sources { get; } = new();
        public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;
        public void Dispose() => _listener.Dispose();

        /// <summary>Windows opens a connection before this server has noted it, so a test that counts them has to wait.</summary>
        public async Task Noted(int connections)
        {
            for (var i = 0; i < 500 && Sources.Count < connections; i++) await Task.Delay(10);
            Assert.Equal(connections, Sources.Count);
        }

        private async Task Accept()
        {
            while (true)
            {
                var client = await _listener.AcceptTcpClientAsync();
                Sources.Enqueue(((IPEndPoint)client.Client.RemoteEndPoint!).Address.ToString());
                _ = Serve(client);
            }
        }

        private static async Task Serve(TcpClient client)
        {
            using (client)
            {
                var stream = client.GetStream();
                var buffer = new byte[65536];
                var length = await stream.ReadAtLeastAsync(buffer, 4, false);
                if (buffer.AsSpan(0, 4).SequenceEqual("ECHO"u8))
                {
                    await stream.WriteAsync(buffer.AsMemory(4, length - 4));
                    await stream.CopyToAsync(stream);
                    return;
                }

                var text = Encoding.ASCII.GetString(buffer, 0, length);
                if (text.StartsWith("POST") && text.EndsWith("\r\n\r\n")) length += await stream.ReadAsync(buffer.AsMemory(length));
                await stream.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Length: {length}\r\nConnection: close\r\n\r\n"));
                await stream.WriteAsync(buffer.AsMemory(0, length));
            }
        }
    }
}
