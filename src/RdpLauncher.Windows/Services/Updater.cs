using System.Diagnostics;
using System.Reflection;
using RdpLauncher.Core;

namespace RdpLauncher.Windows.Services;

/// <summary>Checks GitHub Releases and swaps in a new RdpLauncher.exe.</summary>
public static class Updater
{
    public const string AssetName = "RdpLauncher.exe";

    public static Version CurrentVersion
    {
        get
        {
            var info = Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
            return UpdateChecker.ParseVersion(info) ?? new Version(0, 0, 0);
        }
    }

    /// <summary>The newer release, or null if up to date / no releases.</summary>
    public static async Task<ReleaseInfo?> FindUpdateAsync(CancellationToken ct = default)
    {
        var latest = await UpdateChecker.GetLatestAsync("RdpLauncher", ct);
        if (latest is null || !UpdateChecker.IsNewer(latest.Version, CurrentVersion)) return null;
        return latest.Assets.Any(a => a.Name.Equals(AssetName, StringComparison.OrdinalIgnoreCase)) ? latest : null;
    }

    /// <summary>Downloads the new exe, then restarts into it after this process exits.</summary>
    public static async Task InstallAsync(ReleaseInfo release, IProgress<string>? progress = null, CancellationToken ct = default)
    {
        var asset = release.Assets.First(a => a.Name.Equals(AssetName, StringComparison.OrdinalIgnoreCase));
        var current = Environment.ProcessPath ?? throw new InvalidOperationException("Can't find the running exe.");
        var dir = Path.GetDirectoryName(current)!;
        var newExe = Path.Combine(dir, "RdpLauncher.new.exe");

        // Make sure we can write next to the exe (e.g. not in Program Files without admin).
        try { File.WriteAllText(Path.Combine(dir, ".write-test"), ""); File.Delete(Path.Combine(dir, ".write-test")); }
        catch { throw new InvalidOperationException($"Can't update in {dir}. Move RdpLauncher.exe to a folder you own, e.g. %LOCALAPPDATA%\\Programs\\RdpLauncher."); }

        progress?.Report($"Downloading {release.Tag}…");
        using (var http = new HttpClient { Timeout = TimeSpan.FromMinutes(10) })
        {
            http.DefaultRequestHeaders.UserAgent.ParseAdd("RdpLauncher/1");
            using var res = await http.GetAsync(asset.DownloadUrl, HttpCompletionOption.ResponseHeadersRead, ct);
            res.EnsureSuccessStatusCode();
            await using var fs = File.Create(newExe);
            await res.Content.CopyToAsync(fs, ct);
        }
        if (asset.Size > 0 && new FileInfo(newExe).Length != asset.Size)
        {
            File.Delete(newExe);
            throw new InvalidOperationException("The download was incomplete. Try again.");
        }

        var pid = Environment.ProcessId;
        var script = Path.Combine(Path.GetTempPath(), "RdpLauncher-update.cmd");
        File.WriteAllText(script,
            "@echo off\r\n" +
            ":wait\r\n" +
            $"tasklist /FI \"PID eq {pid}\" 2>nul | find \"{pid}\" >nul && (timeout /t 1 /nobreak >nul & goto wait)\r\n" +
            $"move /y \"{newExe}\" \"{current}\" >nul\r\n" +
            $"start \"\" \"{current}\"\r\n" +
            "del \"%~f0\"\r\n");
        Process.Start(new ProcessStartInfo("cmd.exe", $"/c \"{script}\"") { CreateNoWindow = true, UseShellExecute = false });
    }
}
