using System.Net.Http.Headers;
using System.Text.Json;

namespace RdpLauncher.Core;

public sealed class ReleaseAsset
{
    public string Name { get; set; } = "";
    public string DownloadUrl { get; set; } = "";
    public long Size { get; set; }
}

public sealed class ReleaseInfo
{
    public string Tag { get; set; } = "";
    public Version Version { get; set; } = new(0, 0);
    public string PageUrl { get; set; } = "";
    public string Notes { get; set; } = "";
    public List<ReleaseAsset> Assets { get; set; } = new();
}

/// <summary>Checks GitHub Releases for a newer version.</summary>
public static class UpdateChecker
{
    public const string Owner = "IxSOFAxKing";
    public const string Repo = "rdp-launcher";

    public static Version? ParseVersion(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var core = text.Trim().TrimStart('v', 'V').Split('-', '+')[0];
        return Version.TryParse(core.Contains('.') ? core : core + ".0", out var v) ? Normalize(v) : null;
    }

    public static Version Normalize(Version v) => new(v.Major, v.Minor, Math.Max(0, v.Build));

    public static bool IsNewer(Version latest, Version current) => Normalize(latest) > Normalize(current);

    public static async Task<ReleaseInfo?> GetLatestAsync(string productName, CancellationToken ct = default)
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue(productName.Replace(' ', '-'), "1"));
        http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        using var res = await http.GetAsync($"https://api.github.com/repos/{Owner}/{Repo}/releases/latest", ct).ConfigureAwait(false);
        if (res.StatusCode == System.Net.HttpStatusCode.NotFound) return null; // no releases yet
        res.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
        var root = doc.RootElement;
        var tag = root.GetProperty("tag_name").GetString() ?? "";
        var info = new ReleaseInfo
        {
            Tag = tag,
            Version = ParseVersion(tag) ?? new Version(0, 0, 0),
            PageUrl = root.TryGetProperty("html_url", out var u) ? u.GetString() ?? "" : "",
            Notes = root.TryGetProperty("body", out var b) ? b.GetString() ?? "" : "",
        };
        if (root.TryGetProperty("assets", out var assets))
            foreach (var a in assets.EnumerateArray())
                info.Assets.Add(new ReleaseAsset
                {
                    Name = a.GetProperty("name").GetString() ?? "",
                    DownloadUrl = a.GetProperty("browser_download_url").GetString() ?? "",
                    Size = a.TryGetProperty("size", out var s) ? s.GetInt64() : 0,
                });
        return info;
    }
}
