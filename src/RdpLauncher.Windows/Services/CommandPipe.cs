using System.IO.Pipes;
using System.Text;

namespace RdpLauncher.Windows.Services;

/// <summary>
/// Lets a second launch of RdpLauncher.exe pass its command line to the running copy,
/// so shortcuts and stream-deck buttons like "RdpLauncher.exe --connect Laptop" work.
/// </summary>
public static class CommandPipe
{
    private static string PipeName => "RdpLauncher.Commands." + Environment.UserName;

    public static bool TrySend(string[] args)
    {
        try
        {
            using var client = new NamedPipeClientStream(".", PipeName, PipeDirection.Out);
            client.Connect(2000);
            var bytes = Encoding.UTF8.GetBytes(string.Join("\u001f", args));
            client.Write(bytes, 0, bytes.Length);
            return true;
        }
        catch { return false; }
    }

    public static void Listen(Action<string[]> onCommand, CancellationToken ct)
    {
        _ = Task.Run(async () =>
        {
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
                catch { await Task.Delay(500, CancellationToken.None); }
            }
        }, ct);
    }
}
