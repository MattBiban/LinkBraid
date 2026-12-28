using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LinkBraid.Core;
using LinkBraid.Core.Updating;

namespace LinkBraid.App;

/// <summary>The version and its updates, for the settings window and as a message in the main window.</summary>
public sealed partial class UpdatesViewModel : ObservableObject
{
    private readonly Updater _updater;
    private readonly SettingsStore _settings;

    public UpdatesViewModel(Updater updater, SettingsStore settings)
    {
        _updater = updater;
        _settings = settings;
        LooksByItself = settings.Current.LookForUpdates;
        updater.Changed += Refresh;
    }

    /// <summary>Something is on that the update would switch off.</summary>
    internal Func<bool> Disturbs { get; init; } = () => false;

    internal Func<string, bool> Confirm { get; init; } = _ => true;

    internal Action<string> OpenPage { get; init; } = page => Process.Start(new ProcessStartInfo(page) { UseShellExecute = true })?.Dispose();

    /// <summary>For example "LinkBraid 1.2.0".</summary>
    public string Version => $"LinkBraid {_updater.Current}";

    public string Status => _updater.State switch
    {
        { Step: UpdateStep.Looking } => "Looking for a newer version…",
        { Step: UpdateStep.IsNewest } => "This is the newest version.",
        { Step: UpdateStep.Found, Newer: var newer, Problem: "" } => $"LinkBraid {newer} is out. You have {_updater.Current}.",
        { Step: UpdateStep.Downloading, Newer: var newer } => $"Downloading LinkBraid {newer}…",
        { Step: UpdateStep.Installing, Newer: var newer } => $"Installing LinkBraid {newer}. This window closes, then opens again.",
        { Problem: var problem } => problem,
    };

    public string ActionText => _updater.State.Step is not UpdateStep.Found ? "Look for an update" : _updater.CanInstall ? "Update now" : "Open download page";

    [ObservableProperty] public partial bool LooksByItself { get; set; }

    /// <summary>The message for the main window. Null when there is no update.</summary>
    internal Notice? Notice => _updater.State is { Newer: { } newer, Step: var step and not UpdateStep.Failed and not UpdateStep.Looking }
        ? new($"update {newer}", NoticeKind.Info, Status, step == UpdateStep.Found ? NoticeAction.Update : NoticeAction.None) : null;

    internal event Action? Changed;

    internal Task TickAsync(TimeSpan now) => _updater.TickAsync(now, _settings.Current.LookForUpdates);

    private bool CanAct => _updater.State.Step is not (UpdateStep.Looking or UpdateStep.Downloading or UpdateStep.Installing);

    [RelayCommand(CanExecute = nameof(CanAct))]
    private async Task ActAsync()
    {
        if (_updater.State is not { Step: UpdateStep.Found, Newer: { } newer })
        {
            await _updater.LookAsync();
            return;
        }

        if (!_updater.CanInstall) OpenPage($"{Updater.Page}/tag/v{newer}");
        else if (!Disturbs() || Confirm("LinkBraid closes for a few seconds. That switches Combine and Gaming mode off, so switch them on again afterwards.\n\nUpdate now?")) await _updater.InstallAsync();
    }

    partial void OnLooksByItselfChanged(bool value) => _settings.Update(s => s with { LookForUpdates = value });

    private void Refresh()
    {
        OnPropertyChanged(nameof(Status));
        OnPropertyChanged(nameof(ActionText));
        ActCommand.NotifyCanExecuteChanged();
        Changed?.Invoke();
    }
}
