using System.Net;

namespace LinkBraid.Core.Combining;

/// <summary>A ticked line as the chooser sees it.</summary>
/// <param name="CapacityBps">Zero while there is no speed data yet.</param>
public sealed record MergeLine(Guid Id, IPAddress Address, uint InterfaceIndex, bool IsHealthy, double UseBps, double CapacityBps);

/// <summary>One proxy connection placed on one line. Hand it back with <see cref="AdapterChooser.Closed"/>.</summary>
public sealed record Assignment(MergeLine Line, string Host, string Site);

/// <summary>Chooses the line for every new proxy connection. Makes no network calls.</summary>
public sealed class AdapterChooser
{
    private const int ConnectionsBeforeSpreading = 4;
    private const double LeastShareOfBest = 0.25;
    private const double EnoughDataBps = 100_000;
    private static readonly TimeSpan SiteMemory = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan JustAssigned = TimeSpan.FromSeconds(5); // speeds need this long to show a new connection
    private const int SitesBeforeTidying = 1000;

    private sealed class Site
    {
        public Guid Line;
        public int Open;
        public TimeSpan LastUsed;
    }

    private readonly Lock _lock = new();
    private readonly Dictionary<string, Site> _sites = [];
    private readonly Dictionary<string, int> _openPerHost = [];
    private readonly Dictionary<Guid, int> _openPerLine = [];
    private readonly Queue<(TimeSpan Time, Guid Line)> _assigned = new();
    private HashSet<string> _keepOnOneLine = [];

    /// <summary>The ticked lines, in a steady order.</summary>
    public IReadOnlyList<MergeLine> Lines { get; set; } = [];

    /// <summary>The line that Windows sends games and calls to. It may be one the user has not ticked.</summary>
    public Guid? Main { get; set; }

    /// <summary>The main line while Gaming mode is on. Used only when no other line is healthy.</summary>
    public Guid? KeepClear { get; set; }

    public bool KeepSitesTogether { get; set; } = true;

    public IEnumerable<string> KeepOnOneLine
    {
        set => _keepOnOneLine = [.. value.Select(SiteName.OfEntry).Where(site => site.Length > 0)];
    }

    /// <param name="failed">A line that just failed to connect, for the one retry.</param>
    /// <param name="onMain">For games and calls, which stay on the main line as long as it works.</param>
    /// <returns>Null when no line can take it.</returns>
    public Assignment? Choose(string host, TimeSpan now, Guid? failed = null, bool onMain = false)
    {
        host = host.ToLowerInvariant();
        lock (_lock)
        {
            var eligible = Lines.Where(l => l.IsHealthy && l.Id != failed).ToList();
            var main = onMain ? eligible.Find(l => l.Id == Main) : null;
            if (eligible.Any(l => l.Id != KeepClear)) eligible.RemoveAll(l => l.Id == KeepClear);
            if (eligible.Count == 0) return null;

            var name = SiteName.Of(host);
            var mustKeep = _keepOnOneLine.Contains(name);
            if (main is not null) name = "main " + name; // remembered apart, so a game does not pull its maker's website along
            var isSpreading = !mustKeep && (!KeepSitesTogether || _openPerHost.GetValueOrDefault(host) >= ConnectionsBeforeSpreading);
            var site = _sites.GetValueOrDefault(name);
            var remembered = site is not null && (site.Open > 0 || now - site.LastUsed <= SiteMemory) ? eligible.Find(l => l.Id == site.Line) : null;

            var line = main ?? (!isSpreading && remembered is not null ? remembered : MostFree(eligible, now));
            if (site is null) _sites[name] = site = new Site { Line = line.Id };
            else if (remembered is null || main is not null) site.Line = line.Id;

            site.Open++;
            site.LastUsed = now;
            _openPerHost[host] = _openPerHost.GetValueOrDefault(host) + 1;
            _openPerLine[line.Id] = _openPerLine.GetValueOrDefault(line.Id) + 1;
            _assigned.Enqueue((now, line.Id));
            Tidy(now);
            return new Assignment(line, host, name);
        }
    }

    public void Closed(Assignment assignment, TimeSpan now)
    {
        lock (_lock)
        {
            if (_sites.TryGetValue(assignment.Site, out var site))
            {
                site.Open--;
                site.LastUsed = now;
            }

            if (--_openPerHost[assignment.Host] == 0) _openPerHost.Remove(assignment.Host);
            _openPerLine[assignment.Line.Id]--;
        }
    }

    public int OpenOn(Guid line)
    {
        lock (_lock) return _openPerLine.GetValueOrDefault(line);
    }

    /// <summary>
    /// Free capacity, divided by the connections that were just assigned and do not show in the speed yet.
    /// This hands out a burst in proportion to what each line can still carry.
    /// </summary>
    private MergeLine MostFree(List<MergeLine> lines, TimeSpan now)
    {
        while (_assigned.TryPeek(out var oldest) && now - oldest.Time > JustAssigned) _assigned.Dequeue();
        var best = Math.Max(1, lines.Max(l => l.CapacityBps));
        return lines.OrderByDescending(Score).ThenBy(l => _openPerLine.GetValueOrDefault(l.Id)).First();

        double Score(MergeLine line)
        {
            // Light traffic says little about what a line can do, so nobody falls below a quarter of the best.
            var capacity = line.CapacityBps < EnoughDataBps ? best : Math.Max(line.CapacityBps, best * LeastShareOfBest);
            var free = Math.Max(capacity - line.UseBps, capacity * 0.01);
            return free / (1 + _assigned.Count(a => a.Line == line.Id));
        }
    }

    private void Tidy(TimeSpan now)
    {
        if (_sites.Count < SitesBeforeTidying) return;
        foreach (var old in _sites.Where(s => s.Value.Open == 0 && now - s.Value.LastUsed > SiteMemory).Select(s => s.Key).ToList()) _sites.Remove(old);
    }
}
