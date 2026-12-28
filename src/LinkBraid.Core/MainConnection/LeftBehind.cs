using System.Net;
using LinkBraid.Core.Combining;

namespace LinkBraid.Core.MainConnection;

/// <summary>One open connection, as Windows lists it.</summary>
public sealed record OpenConnection(int ProgramId, IPEndPoint From, IPEndPoint To);

public interface IOpenPrograms
{
    IReadOnlyList<OpenConnection> Read();

    /// <summary>Null for a program without a window.</summary>
    string? NameOf(int programId);

    /// <summary>Whether Windows knows this program as a game.</summary>
    bool IsGame(int programId);
}

/// <summary>Finds programs that are still on another line, such as a game that was running before the main line changed. An open connection can't move.</summary>
public static class LeftBehind
{
    /// <param name="carried">The connections that go through the proxy: the outgoing side, and the port of the program on this PC.</param>
    public static IReadOnlyList<(string Program, Line Line)> Find(
        IReadOnlyList<OpenConnection> open, IReadOnlyList<Line> lines, Guid main, IReadOnlyDictionary<IPEndPoint, int> carried, Func<int, string?> nameOf)
    {
        var found =
            from connection in open
            where !Connector.IsWebPort(connection.To.Port) && !Connector.IsHomeAddress(connection.To.Address)
            let line = lines.FirstOrDefault(l => l.Id != main && connection.From.Address.Equals(l.Adapter.Address))
            where line is not null
            let program = ProgramOf(connection)
            where program is not null
            select (program.Value, line);
        return [.. found.Distinct().Select(f => (Program: nameOf(f.Value), Line: f.line)).Where(f => f.Program is not null).Select(f => (f.Program!, f.Line)).Distinct()];

        int? ProgramOf(OpenConnection connection) => carried.TryGetValue(connection.From, out var port)
            ? open.FirstOrDefault(c => c.From.Port == port && IPAddress.IsLoopback(c.From.Address))?.ProgramId
            : connection.ProgramId;
    }
}
