using System.Collections.ObjectModel;
using AudioPriorityTray.Core;

namespace AudioPriorityTray.ViewModels;

/// <summary>One connected device as a dropdown choice.</summary>
public sealed record DeviceOption(string Id, string Name, string Glyph)
{
    // UI Automation and ComboBox text search read the item's string form.
    public override string ToString() => Name;
}

/// <summary>Output or input: the default device picker plus that device's volume and mute.</summary>
public sealed class FlowViewModel(AudioManager manager, DeviceFlow flow) : ObservableObject
{
    private readonly string _noun = flow == DeviceFlow.Output ? "output" : "microphone";
    private DeviceOption? _selectedDevice;
    private double _volume;
    private bool _isMuted;
    private bool _hasLevel;
    private string _note = "";
    private bool _syncing;

    public string Title { get; } = flow == DeviceFlow.Output ? "Output" : "Input";
    public ObservableCollection<DeviceOption> Devices { get; } = [];
    public bool HasDevices => Devices.Count > 0;

    /// <summary>The Windows default; choosing another makes it the default and the profile's preset.</summary>
    public DeviceOption? SelectedDevice
    {
        get => _selectedDevice;
        set
        {
            if (_syncing || value is null || value.Id == _selectedDevice?.Id) return;
            Choose(value);
            // If Windows refused, the box still shows the rejected choice; WPF ignores a change
            // notification raised inside the setter it is calling, so send it once that returns.
            if (_selectedDevice?.Id != value.Id) SynchronizationContext.Current?.Post(_ => OnPropertyChanged(nameof(SelectedDevice)), null);
        }
    }

    /// <summary>
    /// Uses <paramref name="option"/> and makes it the profile's preset. Choosing the device already
    /// playing counts too: it may be standing in for an unplugged preset it should now replace.
    /// </summary>
    public void Choose(DeviceOption option)
    {
        if (manager.Devices(flow).FirstOrDefault(d => d.Id == option.Id) is { } device) manager.SelectDevice(device);
    }

    /// <summary>The default device's volume, 0..100.</summary>
    public double Volume
    {
        get => _volume;
        set
        {
            if (_syncing || Math.Abs(_volume - value) < 0.5) return;
            manager.SetVolume(flow, (float)(value / 100));
        }
    }

    public string VolumeText => $"{_volume:0}%";

    public bool IsMuted
    {
        get => _isMuted;
        private set
        {
            if (!Set(ref _isMuted, value)) return;
            OnPropertyChanged(nameof(MuteLabel));
        }
    }

    /// <summary>The default device has a volume control to show.</summary>
    public bool HasLevel { get => _hasLevel; private set => Set(ref _hasLevel, value); }

    public string MuteGlyph => flow == DeviceFlow.Input
        ? IsMuted ? Glyphs.MicrophoneOff : Glyphs.Microphone
        : IsMuted ? Glyphs.Mute : Glyphs.VolumeLevel((float)(_volume / 100));

    public string MuteLabel => IsMuted ? $"Unmute {_noun}" : $"Mute {_noun}";

    /// <summary>Why the profile's preset isn't the one playing, or that there is nothing to pick.</summary>
    public string Note { get => _note; private set { if (Set(ref _note, value)) OnPropertyChanged(nameof(HasNote)); } }

    public bool HasNote => Note.Length > 0;

    public void ToggleMute() => manager.ToggleMute(flow);

    /// <summary>Mouse-wheel nudge: 2% per notch.</summary>
    public void NudgeVolume(int wheelDelta)
    {
        if (manager.Level(flow) is { } level) manager.SetVolume(flow, level.Volume + wheelDelta / 120f * 0.02f);
    }

    public void Sync()
    {
        _syncing = true;
        try
        {
            var options = manager.Devices(flow).Select(d => new DeviceOption(d.Id, d.Name, GlyphFor(d))).ToList();
            var rebuilt = !Devices.SequenceEqual(options);
            if (rebuilt)
            {
                Devices.Clear();
                foreach (var option in options) Devices.Add(option);
                OnPropertyChanged(nameof(HasDevices));
            }

            // Clearing the list blanks the box's selection. Bound by value it would stay blank when the
            // default is unchanged, since re-sending the same value is a no-op; the item is re-sent instead.
            var current = Devices.FirstOrDefault(o => o.Id == manager.CurrentId(flow));
            if (!Set(ref _selectedDevice, current, nameof(SelectedDevice)) && rebuilt)
                OnPropertyChanged(nameof(SelectedDevice));

            var level = manager.Level(flow);
            HasLevel = level is not null;
            IsMuted = level?.IsMuted ?? false;
            if (Set(ref _volume, Math.Round((level?.Volume ?? 0) * 100), nameof(Volume)))
                OnPropertyChanged(nameof(VolumeText));
            OnPropertyChanged(nameof(MuteGlyph));

            Note = !HasDevices ? $"No {(flow == DeviceFlow.Output ? "output devices" : "microphones")} connected"
                : manager.Preset(flow) is { } preset && !manager.IsConnected(preset.Id) ? $"Preset {preset.Name} isn't connected"
                : "";
        }
        finally
        {
            _syncing = false;
        }
    }

    private string GlyphFor(AudioDevice device) =>
        device.Flow == DeviceFlow.Input ? Glyphs.Microphone
        : manager.IsHeadphone(device) ? Glyphs.Headphone
        : Glyphs.Volume;
}
