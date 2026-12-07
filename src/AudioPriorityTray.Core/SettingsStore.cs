using System.Text.Json;
using System.Text.Json.Serialization;

namespace AudioPriorityTray.Core;

public sealed class StoredDevice
{
    public required string Id { get; set; }
    public required string Name { get; set; }
    public bool IsInput { get; set; }
    public bool IsHeadphoneFormFactor { get; set; }
    public DateTimeOffset LastSeen { get; set; }
}

/// <summary>
/// Persists the active profile, each profile's device picks and the memory of every device ever
/// seen. Every mutation is written through to disk immediately.
/// </summary>
public sealed class SettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    private readonly string _path;
    private readonly SettingsData _data;

    public SettingsStore(string path)
    {
        _path = path;
        IsFirstRun = !File.Exists(path);
        _data = Load(path);
    }

    /// <summary>No settings existed when the store was opened.</summary>
    public bool IsFirstRun { get; }

    public static string DefaultDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AudioPriorityTray");

    // MARK: Known devices

    public IReadOnlyList<StoredDevice> KnownDevices => _data.KnownDevices;

    public StoredDevice? GetStoredDevice(string id) => _data.KnownDevices.Find(d => d.Id == id);

    public void RememberDevices(IEnumerable<AudioDevice> connected, DateTimeOffset now)
    {
        foreach (var device in connected)
        {
            var stored = GetStoredDevice(device.Id);
            if (stored is null)
            {
                _data.KnownDevices.Add(new StoredDevice
                {
                    Id = device.Id, Name = device.Name, IsInput = device.Flow == DeviceFlow.Input,
                    IsHeadphoneFormFactor = device.IsHeadphoneFormFactor, LastSeen = now,
                });
            }
            else
            {
                stored.Name = device.Name;
                stored.IsHeadphoneFormFactor = device.IsHeadphoneFormFactor;
                stored.LastSeen = now;
            }
        }
        Save();
    }

    // MARK: Profiles

    public Profile ActiveProfile
    {
        get => _data.ActiveProfile;
        set { _data.ActiveProfile = value; Save(); }
    }

    /// <summary>
    /// The devices picked in <paramref name="profile"/>, newest first: the first is the preset and
    /// the rest are the fallbacks used, in order, while it is disconnected.
    /// </summary>
    public IReadOnlyList<string> History(Profile profile, DeviceFlow flow) => HistoryList(profile, flow);

    /// <summary>Makes <paramref name="deviceId"/> the profile's preset, keeping earlier picks as fallbacks.</summary>
    public void RecordPick(Profile profile, DeviceFlow flow, string deviceId)
    {
        var history = HistoryList(profile, flow);
        if (history.Count > 0 && history[0] == deviceId) return;
        history.Remove(deviceId);
        history.Insert(0, deviceId);
        Save();
    }

    private List<string> HistoryList(Profile profile, DeviceFlow flow)
    {
        var devices = profile switch
        {
            Profile.Speakers => _data.Profiles!.Speakers,
            Profile.Headphones => _data.Profiles!.Headphones,
            _ => _data.Profiles!.Manual,
        };
        return flow == DeviceFlow.Output ? devices.Outputs : devices.Inputs;
    }

    // MARK: Persistence

    private static SettingsData Load(string path)
    {
        var data = Read(path);
        if (data.Profiles is null) MigrateRankedLists(data);
        return data;
    }

    /// <summary>
    /// Settings written before profiles ranked devices per mode. Each ranking (ranked devices first,
    /// then the rest of that category in the order they were first seen, minus ignored and never-use
    /// devices) becomes the mode's pick history, so fallbacks follow the old order.
    /// </summary>
    private static void MigrateRankedLists(SettingsData data)
    {
        var excluded = data.NeverUse?.ToHashSet() ?? [];
        var categories = data.DeviceCategories ?? [];
        bool IsHeadphone(StoredDevice device) => categories.TryGetValue(device.Id, out var category)
            ? category == LegacyCategory.Headphone
            : new AudioDevice(device.Id, device.Name, DeviceFlow.Output, device.IsHeadphoneFormFactor).LooksLikeHeadphone;

        List<string> Ranking(List<string>? ranks, List<string>? hidden, Func<StoredDevice, bool> belongs)
        {
            var members = data.KnownDevices.Where(belongs).Select(d => d.Id).ToList();
            var skip = excluded.Union(hidden ?? []).ToHashSet();
            return (ranks ?? []).Where(members.Contains).Concat(members).Distinct().Where(id => !skip.Contains(id)).ToList();
        }

        data.Profiles = new ProfileSet
        {
            Speakers = new ProfileDevices
            {
                Outputs = Ranking(data.SpeakerPriorities, data.HiddenSpeakers, d => !d.IsInput && !IsHeadphone(d)),
                Inputs = Ranking(data.InputPriorities, data.HiddenMics, d => d.IsInput),
            },
            Headphones = new ProfileDevices
            {
                Outputs = Ranking(data.HeadphonePriorities, data.HiddenHeadphones, d => !d.IsInput && IsHeadphone(d)),
                Inputs = Ranking(data.HeadphoneInputPriorities ?? data.InputPriorities,
                    data.HiddenHeadphoneMics ?? data.HiddenMics, d => d.IsInput),
            },
        };
        data.ActiveProfile = data.CustomMode == true ? Profile.Manual
            : data.CurrentMode == LegacyCategory.Headphone ? Profile.Headphones
            : Profile.Speakers;

        data.InputPriorities = data.HeadphoneInputPriorities = data.SpeakerPriorities = data.HeadphonePriorities = null;
        data.HiddenMics = data.HiddenHeadphoneMics = data.HiddenSpeakers = data.HiddenHeadphones = data.NeverUse = null;
        data.DeviceCategories = null;
        data.CurrentMode = null;
        data.CustomMode = data.KeepExternalPicks = null;
    }

    private static SettingsData Read(string path)
    {
        if (!File.Exists(path)) return new SettingsData { Profiles = new ProfileSet() };
        try
        {
            return JsonSerializer.Deserialize<SettingsData>(File.ReadAllText(path), JsonOptions)
                ?? new SettingsData { Profiles = new ProfileSet() };
        }
        catch (JsonException ex)
        {
            // Keep the unreadable file for inspection instead of crashing on every launch.
            var backup = $"{path}.corrupt-{DateTime.Now:yyyyMMdd-HHmmss}";
            File.Move(path, backup);
            Log.Error($"Settings were unreadable ({ex.Message}); moved to {backup} and started fresh.");
            return new SettingsData { Profiles = new ProfileSet() };
        }
    }

    private void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        var temp = _path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(_data, JsonOptions));
        File.Move(temp, _path, overwrite: true);
    }

    private sealed class ProfileDevices
    {
        public List<string> Outputs { get; set; } = [];
        public List<string> Inputs { get; set; } = [];
    }

    private sealed class ProfileSet
    {
        public ProfileDevices Speakers { get; set; } = new();
        public ProfileDevices Headphones { get; set; } = new();
        public ProfileDevices Manual { get; set; } = new();
    }

    private enum LegacyCategory { Speaker, Headphone }

    private sealed class SettingsData
    {
        public Profile ActiveProfile { get; set; } = Profile.Speakers;
        /// <summary>Null only in settings written before profiles; <see cref="Load"/> fills it.</summary>
        public ProfileSet? Profiles { get; set; }
        public List<StoredDevice> KnownDevices { get; set; } = [];

        // Pre-profile fields: read once for migration, then cleared so they are never written again.
        public List<string>? InputPriorities { get; set; }
        public List<string>? HeadphoneInputPriorities { get; set; }
        public List<string>? SpeakerPriorities { get; set; }
        public List<string>? HeadphonePriorities { get; set; }
        public Dictionary<string, LegacyCategory>? DeviceCategories { get; set; }
        public LegacyCategory? CurrentMode { get; set; }
        public bool? CustomMode { get; set; }
        public bool? KeepExternalPicks { get; set; }
        public List<string>? HiddenMics { get; set; }
        public List<string>? HiddenHeadphoneMics { get; set; }
        public List<string>? HiddenSpeakers { get; set; }
        public List<string>? HiddenHeadphones { get; set; }
        public List<string>? NeverUse { get; set; }
    }
}
