using System.Drawing;
using System.Windows.Forms;
using LinkBraid.Core.Updating;

namespace LinkBraid.App;

/// <summary>The icon next to the clock. The app lives here while its window is closed.</summary>
internal sealed class TrayIcon : IDisposable
{
    private readonly NotifyIcon _icon;
    private readonly ToolStripMenuItem _combine = new("Combine");
    private readonly ToolStripMenuItem _gaming = new("Gaming mode");

    public TrayIcon(MainViewModel view, Action open, Action quit)
    {
        var menu = new ContextMenuStrip();
        _combine.Click += (_, _) => view.IsCombining = !view.IsCombining;
        _gaming.Click += (_, _) => view.IsGaming = !view.IsGaming;
        menu.Items.Add("Open LinkBraid", null, (_, _) => open());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.AddRange(_combine, _gaming);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Quit", null, (_, _) => quit());
        menu.Opening += (_, _) =>
        {
            (_combine.Checked, _combine.Enabled) = (view.IsCombining, view.CanCombine);
            (_gaming.Checked, _gaming.Enabled) = (view.IsGaming, view.CanGame);
        };

        _icon = new NotifyIcon { Icon = LoadIcon(), Text = $"LinkBraid {Updater.ThisVersion}", ContextMenuStrip = menu, Visible = true };
        _icon.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left) open();
        };
    }

    /// <summary>A small Windows notification, for when the window is not visible.</summary>
    public void Tell(string text) => _icon.ShowBalloonTip(5000, "LinkBraid", text, ToolTipIcon.None);

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Dispose();
    }

    private static Icon LoadIcon() => Icon.ExtractAssociatedIcon(Environment.ProcessPath!) ?? SystemIcons.Application;
}
