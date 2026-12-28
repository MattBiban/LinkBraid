using System.Windows;

namespace LinkBraid.App;

public partial class SettingsWindow : Window
{
    public SettingsWindow()
    {
        InitializeComponent();
        ThemeColours.Follow(this);
        Height = Math.Min(Height, SystemParameters.WorkArea.Height);
        Loaded += (_, _) => PingTarget.Focus();
    }
}
