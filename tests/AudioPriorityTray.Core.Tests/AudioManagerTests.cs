using static AudioPriorityTray.Core.Tests.FakeAudioDeviceService;

namespace AudioPriorityTray.Core.Tests;

public sealed class AudioManagerTests : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory("AudioPriorityTrayTests").FullName;
    private readonly SettingsStore _store;
    private readonly ManualTime _time = new();

    public AudioManagerTests() => _store = new SettingsStore(Path.Combine(_directory, "settings.json"));

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    private AudioManager Start(FakeAudioDeviceService service) => new(service, _store, _time);

    private void Picks(Profile profile, DeviceFlow flow, params string[] oldestFirst)
    {
        foreach (var id in oldestFirst) _store.RecordPick(profile, flow, id);
    }

    [Fact]
    public void Startup_applies_the_active_profiles_presets()
    {
        Picks(Profile.Speakers, DeviceFlow.Output, "desk", "monitor");
        Picks(Profile.Speakers, DeviceFlow.Input, "usb-mic");
        var service = new FakeAudioDeviceService().With(Output("desk"), Output("monitor"), Input("webcam"), Input("usb-mic"));

        var manager = Start(service);

        Assert.Equal("monitor", service.DefaultOutput);
        Assert.Equal("usb-mic", service.DefaultInput);
        Assert.Equal("monitor", manager.CurrentOutputId);
    }

    [Fact]
    public void A_profile_without_picks_starts_from_the_windows_default()
    {
        var service = new FakeAudioDeviceService().With(Output("desk"), Output("monitor"), Input("mic"));

        var manager = Start(service);

        Assert.Empty(service.SetDefaultCalls);
        Assert.Equal("desk", manager.Preset(DeviceFlow.Output)?.Id);
        Assert.Equal("mic", manager.Preset(DeviceFlow.Input)?.Id);
    }

    [Fact]
    public void First_run_starts_in_headphones_when_headphones_are_playing()
    {
        var service = new FakeAudioDeviceService().With(Output("hp", "Headphones (G522)"), Output("desk", "Desk Speakers"));

        var manager = Start(service);

        Assert.Equal(Profile.Headphones, manager.ActiveProfile);
        Assert.Equal("hp", service.DefaultOutput);
    }

    [Fact]
    public void Selecting_a_device_makes_it_the_default_and_the_profiles_preset()
    {
        var service = new FakeAudioDeviceService().With(Output("desk"), Output("monitor"));
        var manager = Start(service);

        manager.SelectDevice(Output("monitor"));

        Assert.Equal("monitor", service.DefaultOutput);
        Assert.Equal(["monitor", "desk"], _store.History(Profile.Speakers, DeviceFlow.Output));
    }

    [Fact]
    public void Selecting_the_stand_in_device_makes_it_the_preset_without_switching()
    {
        Picks(Profile.Speakers, DeviceFlow.Output, "desk", "usb");
        var service = new FakeAudioDeviceService().With(Output("desk"));
        var manager = Start(service);
        service.SetDefaultCalls.Clear();

        manager.SelectDevice(Output("desk"));

        Assert.Empty(service.SetDefaultCalls);
        Assert.Equal(["desk", "usb"], _store.History(Profile.Speakers, DeviceFlow.Output));
        Assert.Equal("desk", manager.Preset(DeviceFlow.Output)?.Id);
    }

    [Fact]
    public void Each_profile_applies_its_own_presets()
    {
        Picks(Profile.Speakers, DeviceFlow.Output, "desk");
        Picks(Profile.Speakers, DeviceFlow.Input, "webcam");
        Picks(Profile.Headphones, DeviceFlow.Output, "hp");
        Picks(Profile.Headphones, DeviceFlow.Input, "headset-mic");
        var service = new FakeAudioDeviceService().With(Output("desk"), Headphone("hp"), Input("webcam"), Input("headset-mic"));
        var manager = Start(service);

        manager.SetProfile(Profile.Headphones);
        Assert.Equal(("hp", "headset-mic"), (service.DefaultOutput, service.DefaultInput));

        manager.SetProfile(Profile.Speakers);
        Assert.Equal(("desk", "webcam"), (service.DefaultOutput, service.DefaultInput));
    }

    [Fact]
    public void An_unplugged_preset_falls_back_to_the_latest_connected_pick_and_comes_back()
    {
        Picks(Profile.Speakers, DeviceFlow.Output, "desk", "monitor");
        var service = new FakeAudioDeviceService().With(Output("tv"), Output("desk"), Output("monitor"));
        var manager = Start(service);

        service.Disconnect("monitor");
        Assert.Equal("desk", service.DefaultOutput);

        _time.Advance(TimeSpan.FromMinutes(1));
        service.Connect(Output("monitor"));
        Assert.Equal("monitor", service.DefaultOutput);
        Assert.Equal(["monitor", "desk"], _store.History(Profile.Speakers, DeviceFlow.Output));
    }

    [Fact]
    public void With_no_pick_connected_the_windows_default_stands_without_becoming_the_preset()
    {
        Picks(Profile.Speakers, DeviceFlow.Output, "monitor");
        var service = new FakeAudioDeviceService().With(Output("monitor"), Output("desk"));
        var manager = Start(service);

        service.Disconnect("monitor");

        Assert.Equal("desk", manager.CurrentOutputId);
        Assert.Equal("monitor", manager.Preset(DeviceFlow.Output)?.Id);
        Assert.False(manager.IsConnected("monitor"));
    }

    [Fact]
    public void Connecting_a_headphone_switches_to_headphones_and_unplugging_it_switches_back()
    {
        Picks(Profile.Speakers, DeviceFlow.Output, "desk");
        var service = new FakeAudioDeviceService().With(Output("desk"));
        var manager = Start(service);

        service.Connect(Headphone("hp"));
        Assert.Equal(Profile.Headphones, manager.ActiveProfile);
        Assert.Equal("hp", service.DefaultOutput);

        _time.Advance(TimeSpan.FromMinutes(1));
        service.Disconnect("hp");
        Assert.Equal(Profile.Speakers, manager.ActiveProfile);
        Assert.Equal("desk", service.DefaultOutput);
    }

    [Fact]
    public void A_device_picked_only_as_a_speaker_never_triggers_headphones()
    {
        Picks(Profile.Speakers, DeviceFlow.Output, "desk", "studio");
        var service = new FakeAudioDeviceService().With(Output("desk"));
        var manager = Start(service);

        service.Connect(new AudioDevice("studio", "Studio Headphones out", DeviceFlow.Output));

        Assert.Equal(Profile.Speakers, manager.ActiveProfile);
        Assert.Equal("studio", service.DefaultOutput);
    }

    [Fact]
    public void Manual_is_never_entered_or_left_automatically()
    {
        var service = new FakeAudioDeviceService().With(Output("desk"));
        var manager = Start(service);
        manager.SetProfile(Profile.Manual);

        service.Connect(Headphone("hp"));

        Assert.Equal(Profile.Manual, manager.ActiveProfile);
        Assert.Equal("desk", service.DefaultOutput);
    }

    [Fact]
    public void A_default_picked_in_windows_becomes_the_active_profiles_preset()
    {
        var service = new FakeAudioDeviceService().With(Output("desk"), Output("monitor"), Input("mic"), Input("webcam"));
        var manager = Start(service);

        service.ChangeDefaultExternally("monitor");
        service.ChangeDefaultExternally("webcam");

        Assert.Equal("monitor", service.DefaultOutput);
        Assert.Equal("monitor", manager.Preset(DeviceFlow.Output)?.Id);
        Assert.Equal("webcam", manager.Preset(DeviceFlow.Input)?.Id);
        Assert.Empty(service.SetDefaultCalls);
        Assert.Empty(_store.History(Profile.Headphones, DeviceFlow.Output));
    }

    [Fact]
    public void A_default_moved_by_windows_right_after_a_device_change_is_reverted()
    {
        var service = new FakeAudioDeviceService().With(Output("desk"));
        var manager = Start(service);

        service.Connect(Output("usb"));
        _time.Advance(TimeSpan.FromMilliseconds(500));
        service.ChangeDefaultExternally("usb");

        Assert.Equal("desk", service.DefaultOutput);
        Assert.Equal(["desk"], _store.History(Profile.Speakers, DeviceFlow.Output));
    }

    [Fact]
    public void Volume_and_mute_act_on_each_flows_default_endpoint()
    {
        var service = new FakeAudioDeviceService().With(Output("desk"), Input("mic"), Input("webcam"));
        var manager = Start(service);

        manager.SetVolume(DeviceFlow.Output, 1.4f);
        manager.SetVolume(DeviceFlow.Input, 0.3f);
        manager.ToggleMute(DeviceFlow.Input);

        Assert.Equal(new EndpointLevel(1f, false), manager.OutputLevel);
        Assert.Equal(new EndpointLevel(0.3f, true), manager.InputLevel);
        Assert.Equal(new EndpointLevel(0.3f, true), service.GetLevel("mic"));
        Assert.Equal(new EndpointLevel(0.5f, false), service.GetLevel("webcam"));
    }

    [Fact]
    public void Level_changes_made_in_windows_are_tracked()
    {
        var service = new FakeAudioDeviceService().With(Output("desk"), Input("mic"));
        var manager = Start(service);
        var raised = 0;
        manager.Changed += (_, _) => raised++;

        service.ChangeLevelExternally("mic", muted: true);
        service.ChangeLevelExternally("desk", volume: 0.8f);

        Assert.True(manager.InputLevel?.IsMuted);
        Assert.Equal(0.8f, manager.OutputLevel?.Volume);
        Assert.Equal(2, raised);
    }

    [Fact]
    public void Levels_follow_the_default_when_it_changes()
    {
        var service = new FakeAudioDeviceService().With(Output("desk"), Output("monitor"));
        service.ChangeLevelExternally("monitor", volume: 0.9f, muted: true);
        var manager = Start(service);

        manager.SelectDevice(Output("monitor"));

        Assert.Equal(new EndpointLevel(0.9f, true), manager.OutputLevel);
    }

    [Fact]
    public void Without_a_microphone_there_is_no_input_level_and_mute_does_nothing()
    {
        var service = new FakeAudioDeviceService().With(Output("desk"));
        var manager = Start(service);

        manager.ToggleMute(DeviceFlow.Input);
        manager.SetVolume(DeviceFlow.Input, 1f);

        Assert.Null(manager.InputLevel);
        Assert.False(service.GetLevel("desk")?.IsMuted);
    }

    private sealed class ManualTime : TimeProvider
    {
        private DateTimeOffset _now = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan by) => _now += by;
    }
}
