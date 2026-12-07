using static AudioPriorityTray.Core.Tests.FakeAudioDeviceService;

namespace AudioPriorityTray.Core.Tests;

public sealed class SettingsStoreTests : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory("AudioPriorityTrayTests").FullName;

    private string SettingsPath => Path.Combine(_directory, "settings.json");

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    [Fact]
    public void Settings_survive_a_reload()
    {
        var store = new SettingsStore(SettingsPath);
        store.ActiveProfile = Profile.Manual;
        store.RecordPick(Profile.Manual, DeviceFlow.Output, "desk");
        store.RecordPick(Profile.Manual, DeviceFlow.Output, "monitor");
        store.RecordPick(Profile.Headphones, DeviceFlow.Input, "headset-mic");

        var reloaded = new SettingsStore(SettingsPath);

        Assert.False(reloaded.IsFirstRun);
        Assert.Equal(Profile.Manual, reloaded.ActiveProfile);
        Assert.Equal(["monitor", "desk"], reloaded.History(Profile.Manual, DeviceFlow.Output));
        Assert.Equal(["headset-mic"], reloaded.History(Profile.Headphones, DeviceFlow.Input));
        Assert.Empty(reloaded.History(Profile.Speakers, DeviceFlow.Input));
    }

    [Fact]
    public void A_repeated_pick_moves_to_the_front_without_duplicating()
    {
        var store = new SettingsStore(SettingsPath);
        store.RecordPick(Profile.Speakers, DeviceFlow.Output, "a");
        store.RecordPick(Profile.Speakers, DeviceFlow.Output, "b");

        store.RecordPick(Profile.Speakers, DeviceFlow.Output, "a");

        Assert.Equal(["a", "b"], store.History(Profile.Speakers, DeviceFlow.Output));
    }

    [Fact]
    public void Ranked_lists_migrate_into_profile_histories()
    {
        File.WriteAllText(SettingsPath, """
            {
              "speakerPriorities": ["monitor", "desk", "jack"],
              "headphonePriorities": ["buds", "headset"],
              "inputPriorities": ["usb-mic", "webcam"],
              "headphoneInputPriorities": ["headset-mic", "usb-mic"],
              "hiddenSpeakers": ["hdmi"],
              "neverUse": ["webcam"],
              "deviceCategories": { "jack": "headphone" },
              "currentMode": "headphone",
              "customMode": false,
              "keepExternalPicks": true,
              "knownDevices": [
                { "id": "desk", "name": "Speakers (Realtek)" },
                { "id": "headset", "name": "Fones de ouvido (USB Headset)", "isHeadphoneFormFactor": true },
                { "id": "hdmi", "name": "LG TV (HDMI)" },
                { "id": "monitor", "name": "Monitor speakers" },
                { "id": "buds", "name": "Galaxy Buds" },
                { "id": "jack", "name": "Line out" },
                { "id": "unranked", "name": "USB DAC" },
                { "id": "usb-mic", "name": "USB mic", "isInput": true },
                { "id": "webcam", "name": "Webcam", "isInput": true },
                { "id": "headset-mic", "name": "Headset mic", "isInput": true }
              ]
            }
            """);

        var store = new SettingsStore(SettingsPath);

        Assert.Equal(Profile.Headphones, store.ActiveProfile);
        Assert.Equal(["monitor", "desk", "unranked"], store.History(Profile.Speakers, DeviceFlow.Output));
        Assert.Equal(["buds", "headset", "jack"], store.History(Profile.Headphones, DeviceFlow.Output));
        Assert.Equal(["usb-mic", "headset-mic"], store.History(Profile.Speakers, DeviceFlow.Input));
        Assert.Equal(["headset-mic", "usb-mic"], store.History(Profile.Headphones, DeviceFlow.Input));
        Assert.Empty(store.History(Profile.Manual, DeviceFlow.Output));
    }

    [Fact]
    public void Migrated_settings_are_saved_without_the_old_fields()
    {
        File.WriteAllText(SettingsPath, """{ "speakerPriorities": ["desk"], "customMode": true, "knownDevices": [{ "id": "desk", "name": "Desk" }] }""");
        var store = new SettingsStore(SettingsPath);

        store.RememberDevices([Output("desk", "Desk")], DateTimeOffset.UnixEpoch);

        var json = File.ReadAllText(SettingsPath);
        Assert.DoesNotContain("speakerPriorities", json);
        Assert.DoesNotContain("customMode", json);
        var reloaded = new SettingsStore(SettingsPath);
        Assert.Equal(Profile.Manual, reloaded.ActiveProfile);
        Assert.Equal(["desk"], reloaded.History(Profile.Speakers, DeviceFlow.Output));
    }

    [Fact]
    public void Settings_from_before_per_mode_microphones_seed_both_profiles()
    {
        File.WriteAllText(SettingsPath, """
            { "inputPriorities": ["usb", "webcam"], "hiddenMics": ["webcam"],
              "knownDevices": [{ "id": "webcam", "name": "Webcam", "isInput": true }, { "id": "usb", "name": "USB mic", "isInput": true }] }
            """);

        var store = new SettingsStore(SettingsPath);

        Assert.Equal(["usb"], store.History(Profile.Speakers, DeviceFlow.Input));
        Assert.Equal(["usb"], store.History(Profile.Headphones, DeviceFlow.Input));
    }

    [Fact]
    public void Unreadable_settings_are_set_aside_instead_of_crashing()
    {
        File.WriteAllText(SettingsPath, "{ not json");

        var store = new SettingsStore(SettingsPath);

        Assert.Equal(Profile.Speakers, store.ActiveProfile);
        Assert.Empty(store.History(Profile.Speakers, DeviceFlow.Output));
        Assert.Single(Directory.GetFiles(_directory, "settings.json.corrupt-*"));
    }

    [Theory]
    [InlineData("Headphones (WH-1000XM4)", true)]
    [InlineData("Speakers (Realtek(R) Audio)", false)]
    public void Devices_without_a_headphone_form_factor_are_classified_by_name(string name, bool expected)
    {
        Assert.Equal(expected, Output("id", name).LooksLikeHeadphone);
    }

    [Fact]
    public void Headphone_form_factor_wins_over_a_localized_name()
    {
        var headset = new AudioDevice("id", "Fones de ouvido (G522 LIGHTSPEED)", DeviceFlow.Output, IsHeadphoneFormFactor: true);

        Assert.True(headset.LooksLikeHeadphone);
    }

    [Fact]
    public void Remembered_devices_update_name_and_last_seen()
    {
        var store = new SettingsStore(SettingsPath);
        var first = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        store.RememberDevices([Output("id", "Old name")], first);

        store.RememberDevices([Output("id", "New name")], first.AddDays(3));

        var stored = Assert.Single(store.KnownDevices);
        Assert.Equal("New name", stored.Name);
        Assert.Equal(first.AddDays(3), stored.LastSeen);
    }
}
