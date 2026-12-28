using System.Net;

namespace LinkBraid.Core.Combining;

public static class SiteName
{
    // In front of a two-letter country these are shared endings, as in com.lb and co.uk.
    private static readonly HashSet<string> SharedEndings = ["com", "co", "net", "org", "gov", "gob", "edu", "ac", "ne", "or", "go", "mil"];

    /// <summary>The registrable part of a host name: "www.example.co.uk" becomes "example.co.uk".</summary>
    public static string Of(string host)
    {
        host = host.Trim().TrimEnd('.').ToLowerInvariant();
        if (IPAddress.TryParse(host, out _)) return host;
        var labels = host.Split('.');
        var keep = labels is [.., var second, { Length: 2 }] && SharedEndings.Contains(second) ? 3 : 2;
        return string.Join('.', labels.TakeLast(keep));
    }

    /// <summary>Accepts what people type in the list, including a whole address copied from the browser.</summary>
    public static string OfEntry(string entry)
    {
        var start = entry.IndexOf("://", StringComparison.Ordinal);
        if (start >= 0) entry = entry[(start + 3)..];
        return Of(entry.Split('/', ':', '?')[0]);
    }
}
