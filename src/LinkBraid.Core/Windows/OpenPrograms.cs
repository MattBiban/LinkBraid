using System.Diagnostics;
using LinkBraid.Core.MainConnection;

namespace LinkBraid.Core.Windows;

/// <summary>Reads which program has which connection open. Only looks, and keeps nothing.</summary>
public sealed class OpenPrograms : IOpenPrograms
{
    public IReadOnlyList<OpenConnection> Read() => IpHelper.Connections();

    public string? NameOf(int programId)
    {
        try
        {
            using var program = Process.GetProcessById(programId);
            return program.MainWindowHandle == 0 ? null : program.ProcessName;
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return null; // it has just closed
        }
    }
}
