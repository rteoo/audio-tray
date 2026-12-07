namespace AudioPriorityTray.Core;

/// <summary>
/// Keeps the active profile's devices as the Windows defaults. Each profile remembers the devices
/// picked in it, newest first: the newest is its preset, and while that is unplugged the most
/// recent pick still connected stands in. A default picked in Windows becomes the active profile's
/// new preset. Single-threaded; the audio service raises its events on the owning thread.
/// </summary>
public sealed class AudioManager : IDisposable
{
    /// <summary>
    /// After a device comes or goes, Windows may move the default on its own a moment later, in a
    /// separate notification. Inside this window such a move is the system's, not a pick to adopt.
    /// </summary>
    public static readonly TimeSpan SystemSwitchWindow = TimeSpan.FromSeconds(2);

    private readonly IAudioDeviceService _service;
    private readonly TimeProvider _time;
    private HashSet<string> _connectedIds = [];
    private DateTimeOffset _lastDeviceSetChange = DateTimeOffset.MinValue;

    public AudioManager(IAudioDeviceService service, SettingsStore store, TimeProvider? time = null)
    {
        _service = service;
        Store = store;
        _time = time ?? TimeProvider.System;

        RefreshDevices();
        if (store.IsFirstRun) AdoptProfileOfCurrentOutput();
        _service.DevicesChanged += OnDevicesChanged;
        _service.MuteOrVolumeChanged += OnMuteOrVolumeChanged;
        _service.StartListening();

        ApplyProfile();
        RefreshLevels();
    }

    /// <summary>Raised after any state change, on the owning thread.</summary>
    public event EventHandler? Changed;

    public SettingsStore Store { get; }

    public Profile ActiveProfile => Store.ActiveProfile;

    public IReadOnlyList<AudioDevice> OutputDevices { get; private set; } = [];
    public IReadOnlyList<AudioDevice> InputDevices { get; private set; } = [];

    public string? CurrentOutputId { get; private set; }
    public string? CurrentInputId { get; private set; }

    /// <summary>Volume and mute of the default output; null when there is none.</summary>
    public EndpointLevel? OutputLevel { get; private set; }

    /// <summary>Volume and mute of the default microphone; null when there is none.</summary>
    public EndpointLevel? InputLevel { get; private set; }

    public IReadOnlyList<AudioDevice> Devices(DeviceFlow flow) => flow == DeviceFlow.Output ? OutputDevices : InputDevices;

    public string? CurrentId(DeviceFlow flow) => flow == DeviceFlow.Output ? CurrentOutputId : CurrentInputId;

    public EndpointLevel? Level(DeviceFlow flow) => flow == DeviceFlow.Output ? OutputLevel : InputLevel;

    public AudioDevice? CurrentDevice(DeviceFlow flow) => Devices(flow).FirstOrDefault(d => d.Id == CurrentId(flow));

    /// <summary>The active profile's preset for <paramref name="flow"/>, connected or not.</summary>
    public StoredDevice? Preset(DeviceFlow flow) =>
        Store.History(ActiveProfile, flow) is [var id, ..] ? Store.GetStoredDevice(id) : null;

    public bool IsConnected(string deviceId) => _connectedIds.Contains(deviceId);

    // MARK: Actions

    public void SetProfile(Profile profile)
    {
        if (profile != ActiveProfile) Store.ActiveProfile = profile;
        ApplyProfile();
        RefreshLevels();
        RaiseChanged();
    }

    /// <summary>Makes <paramref name="device"/> the Windows default and the active profile's preset.</summary>
    public void SelectDevice(AudioDevice device)
    {
        if (!IsConnected(device.Id)) return;
        if (device.Id != CurrentId(device.Flow))
        {
            if (!_service.SetDefaultDevice(device.Id)) return;
            SetCurrent(device.Flow, device.Id);
        }
        Store.RecordPick(ActiveProfile, device.Flow, device.Id);
        RefreshLevels();
        RaiseChanged();
    }

    public void SetVolume(DeviceFlow flow, float volume)
    {
        if (CurrentId(flow) is not { } id || Level(flow) is not { } level) return;
        volume = Math.Clamp(volume, 0f, 1f);
        _service.SetVolume(id, volume);
        SetLevel(flow, level with { Volume = volume });
        RaiseChanged();
    }

    public void SetMuted(DeviceFlow flow, bool muted)
    {
        if (CurrentId(flow) is not { } id || Level(flow) is not { } level) return;
        _service.SetMuted(id, muted);
        SetLevel(flow, level with { IsMuted = muted });
        RaiseChanged();
    }

    public void ToggleMute(DeviceFlow flow)
    {
        if (Level(flow) is { } level) SetMuted(flow, !level.IsMuted);
    }

    // MARK: Applying the profile

    private void ApplyProfile()
    {
        ApplyPreset(DeviceFlow.Output);
        ApplyPreset(DeviceFlow.Input);
    }

    private void ApplyPreset(DeviceFlow flow)
    {
        var history = Store.History(ActiveProfile, flow);
        var target = history.FirstOrDefault(IsConnected);
        if (target is null)
        {
            // Nothing picked in this profile is here: Windows' default stands. A profile with no
            // picks yet starts from it.
            if (history.Count == 0 && CurrentId(flow) is { } current) Store.RecordPick(ActiveProfile, flow, current);
            return;
        }

        // Setting the default fires a default-changed notification; skipping no-op switches
        // keeps that notification from re-entering this path forever.
        if (target != CurrentId(flow) && _service.SetDefaultDevice(target)) SetCurrent(flow, target);
    }

    /// <summary>
    /// Enters Headphones when a headphone connects, and returns to Speakers once none is left.
    /// Manual is never entered or left automatically.
    /// </summary>
    private void AutoSwitchProfile(IReadOnlySet<string> newlyConnected)
    {
        if (ActiveProfile == Profile.Manual) return;

        var arrived = OutputDevices.FirstOrDefault(d => newlyConnected.Contains(d.Id) && IsHeadphone(d));
        if (ActiveProfile == Profile.Speakers && arrived is not null)
        {
            Store.ActiveProfile = Profile.Headphones;
            // The headphone that triggered the switch is the one to use when none picked before is here.
            if (!Store.History(Profile.Headphones, DeviceFlow.Output).Any(IsConnected))
                Store.RecordPick(Profile.Headphones, DeviceFlow.Output, arrived.Id);
        }
        else if (ActiveProfile == Profile.Headphones && OutputDevices.Count > 0 && !OutputDevices.Any(IsHeadphone))
            Store.ActiveProfile = Profile.Speakers;
    }

    /// <summary>
    /// A device picked only in the Headphones profile is a headphone and one picked only in Speakers
    /// is not, whatever it looks like; otherwise the driver's form factor and the name decide.
    /// </summary>
    public bool IsHeadphone(AudioDevice device)
    {
        var inHeadphones = Store.History(Profile.Headphones, DeviceFlow.Output).Contains(device.Id);
        var inSpeakers = Store.History(Profile.Speakers, DeviceFlow.Output).Contains(device.Id);
        return inHeadphones == inSpeakers ? device.LooksLikeHeadphone : inHeadphones;
    }

    /// <summary>On first run, start in the profile of whatever is playing, so launching never yanks audio off a headset.</summary>
    private void AdoptProfileOfCurrentOutput()
    {
        if (CurrentDevice(DeviceFlow.Output) is { LooksLikeHeadphone: true })
            Store.ActiveProfile = Profile.Headphones;
    }

    // MARK: Refresh

    private void RefreshDevices()
    {
        var connected = _service.GetDevices();
        _connectedIds = connected.Select(d => d.Id).ToHashSet();
        Store.RememberDevices(connected, _time.GetUtcNow());

        OutputDevices = connected.Where(d => d.Flow == DeviceFlow.Output).ToList();
        InputDevices = connected.Where(d => d.Flow == DeviceFlow.Input).ToList();
        CurrentOutputId = _service.GetDefaultDeviceId(DeviceFlow.Output);
        CurrentInputId = _service.GetDefaultDeviceId(DeviceFlow.Input);
    }

    private void RefreshLevels()
    {
        OutputLevel = CurrentOutputId is { } output ? _service.GetLevel(output) : null;
        InputLevel = CurrentInputId is { } input ? _service.GetLevel(input) : null;
    }

    private void SetCurrent(DeviceFlow flow, string id)
    {
        if (flow == DeviceFlow.Output) CurrentOutputId = id;
        else CurrentInputId = id;
    }

    private void SetLevel(DeviceFlow flow, EndpointLevel level)
    {
        if (flow == DeviceFlow.Output) OutputLevel = level;
        else InputLevel = level;
    }

    // MARK: System events

    private void OnDevicesChanged(object? sender, EventArgs e)
    {
        var previous = _connectedIds;
        var (appliedOutput, appliedInput) = (CurrentOutputId, CurrentInputId);
        RefreshDevices();
        var now = _time.GetUtcNow();

        if (!_connectedIds.SetEquals(previous))
        {
            _lastDeviceSetChange = now;
            AutoSwitchProfile(_connectedIds.Except(previous).ToHashSet());
            ApplyProfile();
        }
        else if (now - _lastDeviceSetChange < SystemSwitchWindow)
        {
            ApplyProfile();
        }
        else
        {
            AdoptExternalPick(DeviceFlow.Output, appliedOutput);
            AdoptExternalPick(DeviceFlow.Input, appliedInput);
        }
        RefreshLevels();
        RaiseChanged();
    }

    /// <summary>With the same devices present, a new default was picked in Windows: the profile follows it.</summary>
    private void AdoptExternalPick(DeviceFlow flow, string? applied)
    {
        if (CurrentId(flow) is { } current && current != applied) Store.RecordPick(ActiveProfile, flow, current);
    }

    private void OnMuteOrVolumeChanged(object? sender, EventArgs e)
    {
        RefreshLevels();
        RaiseChanged();
    }

    private void RaiseChanged() => Changed?.Invoke(this, EventArgs.Empty);

    public void Dispose()
    {
        _service.DevicesChanged -= OnDevicesChanged;
        _service.MuteOrVolumeChanged -= OnMuteOrVolumeChanged;
        _service.Dispose();
    }
}
