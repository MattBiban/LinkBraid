using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;

namespace LinkBraid.App;

public partial class MainWindow : Window
{
    private const double CompactBelow = 620;

    private static readonly DependencyPropertyKey IsCompactKey = DependencyProperty.RegisterReadOnly(nameof(IsCompact), typeof(bool), typeof(MainWindow), new PropertyMetadata(false));

    public MainWindow()
    {
        InitializeComponent();
        ThemeColours.Follow(this);
        Width = Math.Min(Width, SystemParameters.WorkArea.Width);
        Height = Math.Min(Height, SystemParameters.WorkArea.Height);
        SizeChanged += (_, e) => SetValue(IsCompactKey, e.NewSize.Width < CompactBelow);
    }

    /// <summary>A small window, which is also what a normal one looks like at 200% scaling.</summary>
    public bool IsCompact => (bool)GetValue(IsCompactKey.DependencyProperty);

    /// <summary>Set by the app, which owns the settings.</summary>
    internal Action? OpenSettings { get; set; }

    internal bool Confirm(string question) =>
        MessageBox.Show(OwnedWindows.Cast<Window>().LastOrDefault(w => w.IsVisible) ?? this, question, "LinkBraid", MessageBoxButton.OKCancel, MessageBoxImage.Information, MessageBoxResult.Cancel) == MessageBoxResult.OK;

    private void SettingsClicked(object sender, RoutedEventArgs e) => OpenSettings?.Invoke();

    private void CardEntered(object sender, MouseEventArgs e) => Highlight(((sender as FrameworkElement)?.DataContext as LineCardViewModel)?.Id);

    private void CardLeft(object sender, MouseEventArgs e) => Highlight(null);

    private void Highlight(Guid? line)
    {
        if (DataContext is MainViewModel view) view.Graph.Highlighted = line;
    }

    private void ServersOpened(object sender, EventArgs e) => (DataContext as MainViewModel)?.SpeedTest?.FindServersCommand.Execute(null);

    private void NameBoxShown(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (sender is not TextBox { IsVisible: true } box) return;
        Dispatcher.BeginInvoke(() =>
        {
            Keyboard.Focus(box);
            box.SelectAll();
        });
    }

    private void NameBoxLeft(object sender, KeyboardFocusChangedEventArgs e) =>
        ((sender as TextBox)?.DataContext as LineCardViewModel)?.SaveNameCommand.Execute(null);

    /// <summary>The box disappears after Enter or Escape, so the keyboard goes back to the button that opened it.</summary>
    private void NameBoxKey(object sender, KeyEventArgs e)
    {
        if (e.Key is Key.Enter or Key.Escape && sender is TextBox { Tag: Button rename }) Dispatcher.BeginInvoke(() => rename.Focus());
    }

    /// <summary>Scrolling past a closed list would otherwise change the main connection by accident.</summary>
    private void ScrollPageInstead(object sender, MouseWheelEventArgs e)
    {
        if (sender is not ComboBox { IsDropDownOpen: false } list) return;
        e.Handled = true;
        (list.Parent as UIElement)?.RaiseEvent(new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta) { RoutedEvent = MouseWheelEvent });
    }

    /// <summary>Lets a screen reader read a new message out loud.</summary>
    private void MessageShown(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: MessageViewModel message }) return;
        UIElementAutomationPeer.CreatePeerForElement(this)?.RaiseNotificationEvent(
            AutomationNotificationKind.Other, AutomationNotificationProcessing.All, message.Text, message.Key);
    }
}
