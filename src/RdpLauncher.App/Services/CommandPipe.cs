using System.IO.Pipes;
using System.Text;

namespace RdpLauncher.App.Services;

/// <summary>
/// Single instance + command passing. A second launch sends its command line to the running
/// copy, so shortcuts and stream-deck buttons like "RdpLauncher --connect Laptop" work.
/// (Named pipes are Unix domain sockets on Linux.)
/// </summary>
public static class CommandPipe
{
    private static string PipeName => "RdpLauncher.Commands." + Environment.UserName;

    public static bool TrySend(string[] args)
    {
        try
        {
            using var client = new NamedPipeClientStream(".", PipeName, PipeDirection.Out);
            client.Connect(400);
            var bytes = Encoding.UTF8.GetBytes(string.Join("\u001f", args));
            client.Write(bytes, 0, bytes.Length);
            client.Flush();
            return true;
        }
        catch { return false; }
    }

    public static void Listen(Action<string[]> onCommand, CancellationToken ct)
    {
        _ = Task.Run(async () =>
        {
            var cleaned = false;
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    await using var server = new NamedPipeServerStream(PipeName, PipeDirection.In, 1,
                        PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                    await server.WaitForConnectionAsync(ct);
                    using var ms = new MemoryStream();
                    await server.CopyToAsync(ms, ct);
                    var text = Encoding.UTF8.GetString(ms.ToArray());
                    onCommand(text.Length == 0 ? Array.Empty<string>() : text.Split('\u001f'));
                }
                catch (OperationCanceledException) { break; }
                catch (IOException) when (!cleaned && !OperatingSystem.IsWindows())
                {
                    // A crashed copy can leave its socket file behind; remove it once and retry.
                    cleaned = true;
                    try { File.Delete(Path.Combine(Path.GetTempPath(), "CoreFxPipe_" + PipeName)); } catch { }
                }
                catch { await Task.Delay(500, CancellationToken.None); }
            }
        }, ct);
    }
}
