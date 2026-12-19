using System.Diagnostics;
using System.Reflection;
using RdpLauncher.Core;

namespace RdpLauncher.App.Services;

/// <summary>Checks GitHub Releases and swaps in the new program file.</summary>
public static class Updater
{
    public static string AssetName => OperatingSystem.IsWindows() ? "RdpLauncher.exe" : "rdp-launcher-linux-x64";

    public static Version CurrentVersion
    {
        get
        {
            var info = Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
            return UpdateChecker.ParseVersion(info) ?? new Version(0, 0, 0);
        }
    }

    public static async Task<ReleaseInfo?> FindUpdateAsync(CancellationToken ct = default)
    {
        var latest = await UpdateChecker.GetLatestAsync("RdpLauncher", ct);
        if (latest is null || !UpdateChecker.IsNewer(latest.Version, CurrentVersion)) return null;
        return latest.Assets.Any(a => a.Name.Equals(AssetName, StringComparison.OrdinalIgnoreCase)) ? latest : null;
    }

    /// <summary>Downloads the update. The caller then exits the app; the new version starts.</summary>
    public static async Task InstallAsync(ReleaseInfo release, IProgress<string>? progress = null, CancellationToken ct = default)
    {
        var asset = release.Assets.First(a => a.Name.Equals(AssetName, StringComparison.OrdinalIgnoreCase));
        var current = Environment.ProcessPath ?? throw new InvalidOperationException("Can't find the running program file.");
        var dir = Path.GetDirectoryName(current)!;
        var newFile = current + ".new";

        try { File.WriteAllText(Path.Combine(dir, ".write-test"), ""); File.Delete(Path.Combine(dir, ".write-test")); }
        catch
        {
            throw new InvalidOperationException(OperatingSystem.IsWindows()
                ? $"Can't update in {dir}. Move RdpLauncher.exe to a folder you own, e.g. %LOCALAPPDATA%\\Programs\\RdpLauncher."
                : $"Can't update in {dir}. Install with install-linux.sh (it uses ~/.local/bin).");
        }

        progress?.Report($"Downloading {release.Tag}…");
        using (var http = new HttpClient { Timeout = TimeSpan.FromMinutes(10) })
        {
            http.DefaultRequestHeaders.UserAgent.ParseAdd("RdpLauncher/1");
            using var res = await http.GetAsync(asset.DownloadUrl, HttpCompletionOption.ResponseHeadersRead, ct);
            res.EnsureSuccessStatusCode();
            await using var fs = File.Create(newFile);
            await res.Content.CopyToAsync(fs, ct);
        }
        if (asset.Size > 0 && new FileInfo(newFile).Length != asset.Size)
        {
            File.Delete(newFile);
            throw new InvalidOperationException("The download was incomplete. Try again.");
        }

        if (OperatingSystem.IsWindows())
        {
            // Windows locks a running exe: swap it after this process exits.
            var pid = Environment.ProcessId;
            var script = Path.Combine(Path.GetTempPath(), "RdpLauncher-update.cmd");
            File.WriteAllText(script,
                "@echo off\r\n:wait\r\n" +
                $"tasklist /FI \"PID eq {pid}\" 2>nul | find \"{pid}\" >nul && (timeout /t 1 /nobreak >nul & goto wait)\r\n" +
                $"move /y \"{newFile}\" \"{current}\" >nul\r\n" +
                $"start \"\" \"{current}\"\r\n" +
                "del \"%~f0\"\r\n");
            Process.Start(new ProcessStartInfo("cmd.exe", $"/c \"{script}\"") { CreateNoWindow = true, UseShellExecute = false });
        }
        else
        {
            // Linux can replace a running file; start the new one after we exit.
            File.SetUnixFileMode(newFile, (UnixFileMode)0b111_101_101);
            File.Move(newFile, current, overwrite: true);
            var psi = new ProcessStartInfo("/bin/sh") { UseShellExecute = false };
            psi.ArgumentList.Add("-c");
            psi.ArgumentList.Add($"sleep 2; exec \"$0\" --show");
            psi.ArgumentList.Add(current);
            Process.Start(psi);
        }
    }
}
