using System.Collections.ObjectModel;
using System.Text.Json;

namespace RdpLauncher.Core;

/// <summary>Loads and saves the profile list as JSON, and imports/exports single profiles.</summary>
public sealed class ProfileStore
{
    private readonly string _path;
    public ObservableCollection<Profile> Profiles { get; } = new();

    public ProfileStore(string path) => _path = path;

    public void Load()
    {
        Profiles.Clear();
        if (!File.Exists(_path)) return;
        var file = JsonSerializer.Deserialize<ProfileFile>(File.ReadAllText(_path), Json.Options);
        foreach (var p in file?.Profiles ?? new())
        {
            Normalize(p);
            Profiles.Add(p);
        }
    }

    public void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        var tmp = _path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(new ProfileFile { Profiles = Profiles.ToList() }, Json.Options));
        File.Move(tmp, _path, overwrite: true);
    }

    /// <summary>JSON for sharing a profile between devices. Secrets are removed.</summary>
    public static string Export(Profile profile)
    {
        var copy = Json.Clone(profile);
        copy.Helper.ProtectedKey = null;
        return JsonSerializer.Serialize(copy, Json.Options);
    }

    /// <summary>Reads an exported profile (or a full profile file) and gives each one a fresh ID.</summary>
    public static List<Profile> Import(string json)
    {
        using var doc = JsonDocument.Parse(json);
        List<Profile> list = doc.RootElement.TryGetProperty("profiles", out _)
            ? JsonSerializer.Deserialize<ProfileFile>(json, Json.Options)?.Profiles ?? new()
            : new() { JsonSerializer.Deserialize<Profile>(json, Json.Options) ?? throw new FormatException("Not a profile.") };
        foreach (var p in list)
        {
            p.Id = Guid.NewGuid().ToString("N");
            p.Helper.ProtectedKey = null;
            Normalize(p);
        }
        return list;
    }

    private static void Normalize(Profile p)
    {
        p.Display ??= new(); p.Audio ??= new(); p.Devices ??= new(); p.Performance ??= new();
        p.Program ??= new(); p.Network ??= new(); p.Helper ??= new(); p.Linux ??= new();
        p.Display.Monitors ??= new(); p.Devices.DriveLetters ??= new(); p.Devices.DrivePaths ??= new();
    }

    private sealed class ProfileFile
    {
        public int FormatVersion { get; set; } = 1;
        public List<Profile> Profiles { get; set; } = new();
    }
}
