using System.Windows;
using System.Windows.Input;

namespace LinkBraid.App;

public partial class SettingsWindow : Window
{
    public SettingsWindow()
    {
        InitializeComponent();
        ThemeColours.Follow(this);
        Height = Math.Min(Height, SystemParameters.WorkArea.Height);
        Loaded += (_, _) => MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
    }
}
