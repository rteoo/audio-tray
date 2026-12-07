namespace AudioPriorityTray.Core;

public enum DeviceFlow { Input, Output }

/// <summary>
/// A set of preset devices. Speakers and Headphones switch automatically as headphones come and go;
/// Manual is only ever entered and left by hand.
/// </summary>
public enum Profile { Speakers, Headphones, Manual }

/// <summary>
/// A connected audio endpoint. Windows endpoint IDs are stable across reconnects, so <see cref="Id"/>
/// is both the live handle and the persistent key. <see cref="IsHeadphoneFormFactor"/> is the
/// driver-reported form factor (headphones or headset), which unlike the name is not localized.
/// </summary>
public sealed record AudioDevice(string Id, string Name, DeviceFlow Flow, bool IsHeadphoneFormFactor = false)
{
    public bool LooksLikeHeadphone => IsHeadphoneFormFactor || HeadphoneDetection.IsHeadphone(Name);
}

/// <summary>Master volume (0..1) and mute of one endpoint, as Windows reports them.</summary>
public readonly record struct EndpointLevel(float Volume, bool IsMuted);
