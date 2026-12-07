using System.Diagnostics;
using AudioPriorityTray.Core;

namespace AudioPriorityTray.ViewModels;

public sealed class MainViewModel : ObservableObject
{
    private readonly AudioManager _manager;
    private Profile _profile;

    public MainViewModel(AudioManager manager)
    {
        _manager = manager;
        Output = new FlowViewModel(manager, DeviceFlow.Output);
        Input = new FlowViewModel(manager, DeviceFlow.Input);
        manager.Changed += (_, _) => Sync();
        Sync();
    }

    public FlowViewModel Output { get; }
    public FlowViewModel Input { get; }

    public bool IsSpeakersProfile => _profile == Profile.Speakers;
    public bool IsHeadphonesProfile => _profile == Profile.Headphones;
    public bool IsManualProfile => _profile == Profile.Manual;

    public void Sync()
    {
        if (_profile != _manager.ActiveProfile)
        {
            _profile = _manager.ActiveProfile;
            OnPropertyChanged(nameof(IsSpeakersProfile));
            OnPropertyChanged(nameof(IsHeadphonesProfile));
            OnPropertyChanged(nameof(IsManualProfile));
        }
        Output.Sync();
        Input.Sync();
    }

    public void SelectProfile(Profile profile) => _manager.SetProfile(profile);

    public static void OpenSoundSettings() => OpenSettings("ms-settings:sound");

    /// <summary>The tray icon's right-click menu (with "Open") and the flyout's overflow menu.</summary>
    public IReadOnlyList<MenuEntry> BuildAppMenu(Action quit, Action? openFlyout = null)
    {
        var entries = new List<MenuEntry>();
        if (openFlyout is not null) entries.AddRange([new("Open AudioTray", Glyphs.Volume, openFlyout), MenuEntry.Separator]);
        entries.AddRange(
        [
            new("Speakers", null, () => SelectProfile(Profile.Speakers), IsChecked: IsSpeakersProfile),
            new("Headphones", null, () => SelectProfile(Profile.Headphones), IsChecked: IsHeadphonesProfile),
            new("Manual", null, () => SelectProfile(Profile.Manual), IsChecked: IsManualProfile),
            MenuEntry.Separator,
            .. MuteEntry(DeviceFlow.Output, "Mute output"),
            .. MuteEntry(DeviceFlow.Input, "Mute microphone"),
            MenuEntry.Separator,
            new("Sound settings", Glyphs.Settings, OpenSoundSettings),
            LaunchAtLogin.IsManagedByWindows
                ? new("Startup apps settings", null, () => OpenSettings("ms-settings:startupapps"))
                : new("Start with Windows", null, () => LaunchAtLogin.SetEnabled(!LaunchAtLogin.IsEnabled), IsChecked: LaunchAtLogin.IsEnabled),
            MenuEntry.Separator,
            new("Quit", Glyphs.Close, quit),
        ]);
        return entries;
    }

    /// <summary>Quick system mute for the default device; nothing when there is none.</summary>
    private IEnumerable<MenuEntry> MuteEntry(DeviceFlow flow, string header)
    {
        if (_manager.Level(flow) is { } level)
            yield return new(header, null, () => _manager.ToggleMute(flow), IsChecked: level.IsMuted);
    }

    private static void OpenSettings(string uri) =>
        Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true });
}
