using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using LinkBraid.Core;
using LinkBraid.Core.Adapters;
using LinkBraid.Core.MainConnection;
using LinkBraid.Core.Restoring;

namespace LinkBraid.App;

/// <summary>The same exe is the app, the administrator helper, the watchdog and the repair command.</summary>
public static class Program
{
    public const string Restore = "--restore", Helper = "--helper", Watch = "--watch", Tray = "--tray", Sample = "--sample";
    private const string RestoreMetrics = "--restore-metrics"; // with administrator rights
    private const string OnlyOne = @"Local\LinkBraid.App", ShowWindow = @"Local\LinkBraid.Show";
    private const string QuitNow = @"Local\LinkBraid.Quit"; // set by the setup, which also waits until it is gone

    public static string RestorePath => Path.Combine(SettingsStore.DefaultFolder, "restore.json");

    [STAThread]
    public static int Main(string[] args)
    {
        switch (args)
        {
            case [Helper, var pipe, var app]:
                HelperHost.RunAsync(pipe, int.Parse(app), new MetricSwitcher(new WindowsInterfaceMetrics(), new WindowsAdapterSource().Read)).Wait();
                return 0;
            case [Watch, var app]:
                RestoreAfter(int.Parse(app));
                return 0;
            case [Restore]:
                RestoreEverything();
                return 0;
            case [RestoreMetrics, var path]:
                MetricSwitcher.Restore(new WindowsInterfaceMetrics(), new RestoreFile(path).Read().Metrics);
                return 0;
        }

        if (args is [Sample, ..]) return Run(new App(args));
        using var show = new EventWaitHandle(false, EventResetMode.AutoReset, ShowWindow);
        using var single = new Mutex(true, OnlyOne, out var isFirst);
        if (!isFirst)
        {
            show.Set();
            return 0;
        }

        using var quit = new EventWaitHandle(false, EventResetMode.AutoReset, QuitNow);
        return Run(new App(args, show, quit));
    }

    /// <summary>Puts back whatever an earlier run left behind. Asks for administrator rights only when a metric really differs.</summary>
    public static void RestoreEverything()
    {
        var file = new RestoreFile(RestorePath);
        new SystemProxySwitch(new WindowsProxy(), file).TurnOff();
        WindowsStartup.RestoresAtNextStart = false;

        var windows = new WindowsInterfaceMetrics();
        var saved = file.Read().Metrics;
        if (saved.Count == 0) return;
        if (MetricSwitcher.NeedsRestore(windows, saved)) StartSelf([RestoreMetrics, RestorePath], asAdministrator: true)?.WaitForExit();
        if (!MetricSwitcher.NeedsRestore(windows, saved)) file.Update(d => d with { Metrics = [] });
    }

    /// <returns>Null when the user refused administrator rights.</returns>
    public static Process? StartSelf(string[] arguments, bool asAdministrator = false)
    {
        var start = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = asAdministrator, Verb = asAdministrator ? "runas" : "" };
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        try
        {
            return Process.Start(start);
        }
        catch (Win32Exception)
        {
            return null;
        }
    }

    private static int Run(App app)
    {
        app.InitializeComponent();
        return app.Run();
    }

    private static void RestoreAfter(int process)
    {
        try
        {
            using var app = Process.GetProcessById(process);
            app.WaitForExit();
        }
        catch (ArgumentException)
        {
            // It has already ended.
        }

        var file = new RestoreFile(RestorePath);
        // A new run of the app may have started in the meantime, and then these are its settings.
        if (file.Read().Owner != process) return;
        new SystemProxySwitch(new WindowsProxy(), file).TurnOff();
        WindowsStartup.RestoresAtNextStart = false;
    }
}
