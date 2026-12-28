using System.ComponentModel;
using System.Runtime.InteropServices;

namespace LinkBraid.Core.Restoring;

/// <summary>Reads and writes the proxy setting of the current user, the same one as in Windows Settings. Running programs are told about a change.</summary>
public sealed class WindowsProxy : ISystemProxy
{
    private const int Flags = 1, Server = 2, Bypass = 3, AutoConfigUrl = 4, FlagsAsShown = 10;
    private const int PerConnection = 75, SettingsChanged = 39, Refresh = 37;

    [StructLayout(LayoutKind.Sequential)]
    private struct Option
    {
        public int Id;
        public nint Value; // a number or a pointer to text
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct OptionList
    {
        public int Size;
        public nint Connection; // null is the normal network connection
        public int Count, Error;
        public nint Options;
    }

    public ProxyState Read()
    {
        var options = new Option[] { new() { Id = FlagsAsShown }, new() { Id = Server }, new() { Id = Bypass }, new() { Id = AutoConfigUrl } };
        Call(options, (list, size) => InternetQueryOption(0, PerConnection, list, ref size));
        return new((int)options[0].Value, Text(options[1]), Text(options[2]), Text(options[3]));

        static string? Text(Option option)
        {
            if (option.Value == 0) return null;
            var text = Marshal.PtrToStringUni(option.Value);
            Marshal.FreeHGlobal(option.Value);
            return string.IsNullOrEmpty(text) ? null : text;
        }
    }

    public void Write(ProxyState state)
    {
        var texts = new[] { state.Server, state.Bypass, state.AutoConfigUrl }.Select(t => Marshal.StringToHGlobalUni(t ?? "")).ToArray();
        try
        {
            Call(
                [new() { Id = Flags, Value = state.Flags }, new() { Id = Server, Value = texts[0] }, new() { Id = Bypass, Value = texts[1] }, new() { Id = AutoConfigUrl, Value = texts[2] }],
                (list, size) => InternetSetOption(0, PerConnection, list, size));
        }
        finally
        {
            foreach (var text in texts) Marshal.FreeHGlobal(text);
        }

        InternetSetOption(0, SettingsChanged, 0, 0);
        InternetSetOption(0, Refresh, 0, 0);
    }

    private static void Call(Option[] options, Func<nint, int, bool> call)
    {
        var pinned = GCHandle.Alloc(options, GCHandleType.Pinned);
        var size = Marshal.SizeOf<OptionList>();
        var list = Marshal.AllocHGlobal(size);
        try
        {
            Marshal.StructureToPtr(new OptionList { Size = size, Count = options.Length, Options = pinned.AddrOfPinnedObject() }, list, false);
            if (!call(list, size)) throw new Win32Exception();
        }
        finally
        {
            Marshal.FreeHGlobal(list);
            pinned.Free();
        }
    }

    [DllImport("wininet.dll", EntryPoint = "InternetQueryOptionW", SetLastError = true)]
    private static extern bool InternetQueryOption(nint handle, int option, nint buffer, ref int size);

    [DllImport("wininet.dll", EntryPoint = "InternetSetOptionW", SetLastError = true)]
    private static extern bool InternetSetOption(nint handle, int option, nint buffer, int size);
}
