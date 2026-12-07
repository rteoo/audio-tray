namespace AudioPriorityTray.Core;

/// <summary>
/// The system audio surface <see cref="AudioManager"/> drives. Events are raised on the
/// thread that owns the manager (the UI thread in the app).
/// </summary>
public interface IAudioDeviceService : IDisposable
{
    /// <summary>An endpoint was added, removed, changed state or name, or a default changed.</summary>
    event EventHandler? DevicesChanged;

    /// <summary>The volume or mute of any active endpoint changed, from this app or anywhere else.</summary>
    event EventHandler? MuteOrVolumeChanged;

    /// <summary>All currently active endpoints, inputs and outputs.</summary>
    IReadOnlyList<AudioDevice> GetDevices();

    string? GetDefaultDeviceId(DeviceFlow flow);

    /// <summary>Makes the endpoint the system default for every role. Returns false if Windows refused.</summary>
    bool SetDefaultDevice(string deviceId);

    /// <summary>The endpoint's master volume and mute; null when it has no volume control.</summary>
    EndpointLevel? GetLevel(string deviceId);

    /// <summary>Sets the endpoint's master volume, 0..1, the same control the Windows volume flyout moves.</summary>
    void SetVolume(string deviceId, float volume);

    /// <summary>Sets the endpoint's system mute, the same switch Windows Settings flips.</summary>
    void SetMuted(string deviceId, bool muted);

    void StartListening();
}
