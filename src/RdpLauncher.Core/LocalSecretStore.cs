using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace RdpLauncher.Core;

/// <summary>
/// The app's own secret storage (used on Linux instead of the system keyring).
/// Secrets are encrypted with AES-256-GCM; the key lives in a separate file. Both files are
/// readable only by the current user (mode 600). This protects against casual reading and
/// copied config folders, not against someone who can already log in as you.
/// </summary>
public sealed class LocalSecretStore
{
    private readonly string _secretsPath;
    private readonly string _keyPath;
    private readonly object _gate = new();

    public LocalSecretStore(string secretsPath, string keyPath)
    {
        _secretsPath = secretsPath;
        _keyPath = keyPath;
    }

    public static string PasswordName(string host, string user) => $"password:{host.Trim().ToLowerInvariant()}|{user.Trim()}";
    public static string HelperKeyName(string profileId) => $"helper-key:{profileId}";

    public bool Has(string name) { lock (_gate) return Load().ContainsKey(name); }

    public string? Get(string name)
    {
        lock (_gate)
        {
            if (!Load().TryGetValue(name, out var blob)) return null;
            try { return Decrypt(blob); }
            catch (CryptographicException) { return null; } // key file replaced or entry damaged
        }
    }

    public void Set(string name, string value)
    {
        lock (_gate)
        {
            var all = Load();
            all[name] = Encrypt(value);
            Save(all);
        }
    }

    public void Remove(string name)
    {
        lock (_gate)
        {
            var all = Load();
            if (all.Remove(name)) Save(all);
        }
    }

    private Dictionary<string, string> Load()
    {
        if (!File.Exists(_secretsPath)) return new();
        try { return JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(_secretsPath)) ?? new(); }
        catch (JsonException) { return new(); }
    }

    private void Save(Dictionary<string, string> all)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_secretsPath)!);
        var tmp = _secretsPath + ".tmp";
        WritePrivate(tmp, JsonSerializer.Serialize(all, new JsonSerializerOptions { WriteIndented = true }));
        File.Move(tmp, _secretsPath, overwrite: true);
    }

    private byte[] Key()
    {
        if (File.Exists(_keyPath))
        {
            var existing = Convert.FromBase64String(File.ReadAllText(_keyPath).Trim());
            if (existing.Length == 32) return existing;
        }
        var key = RandomNumberGenerator.GetBytes(32);
        Directory.CreateDirectory(Path.GetDirectoryName(_keyPath)!);
        WritePrivate(_keyPath, Convert.ToBase64String(key));
        return key;
    }

    private string Encrypt(string plain)
    {
        var data = Encoding.UTF8.GetBytes(plain);
        var nonce = RandomNumberGenerator.GetBytes(12);
        var cipher = new byte[data.Length];
        var tag = new byte[16];
        using (var aes = new AesGcm(Key(), 16)) aes.Encrypt(nonce, data, cipher, tag);
        return Convert.ToBase64String(nonce.Concat(cipher).Concat(tag).ToArray());
    }

    private string Decrypt(string blob)
    {
        var bytes = Convert.FromBase64String(blob);
        if (bytes.Length < 28) throw new CryptographicException("Entry too short.");
        var nonce = bytes[..12];
        var tag = bytes[^16..];
        var cipher = bytes[12..^16];
        var plain = new byte[cipher.Length];
        using (var aes = new AesGcm(Key(), 16)) aes.Decrypt(nonce, cipher, tag, plain);
        return Encoding.UTF8.GetString(plain);
    }

    /// <summary>Writes a file that only the current user can read (mode 600 on Linux).</summary>
    private static void WritePrivate(string path, string text)
    {
        if (OperatingSystem.IsWindows())
        {
            File.WriteAllText(path, text);
            return;
        }
        // Create with 600 before any content is written.
        using (var fs = new FileStream(path, new FileStreamOptions
        {
            Mode = FileMode.Create,
            Access = FileAccess.Write,
            UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite,
        }))
        using (var w = new StreamWriter(fs)) w.Write(text);
        File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
    }
}
