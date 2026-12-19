using System.Diagnostics;
using System.Net;
using System.Reflection;
using System.Text.Json;
using RdpLauncher.Core;

namespace RdpLauncher.Host;

/// <summary>
/// Small HTTP API on the home network. Every request must be signed with the pairing key.
///   GET  /v1/status          → version, machine name, sessions
///   POST /v1/leave-unlocked  → moves the remote session to the laptop's own screen (tscon)
/// </summary>
public sealed class HelperServer
{
    private readonly HostConfig _config;
    private readonly ReplayGuard _guard = new();
    private readonly Func<List<HelperSession>> _listSessions;
    private readonly Action<int> _moveToConsole;
    private readonly HttpListener _listener = new();

    public static string Version =>
        Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0]
        ?? "0.0.0";

    public HelperServer(HostConfig config, Func<List<HelperSession>> listSessions, Action<int> moveToConsole, string prefixHost = "+")
    {
        _config = config;
        _listSessions = listSessions;
        _moveToConsole = moveToConsole;
        _listener.Prefixes.Add($"http://{prefixHost}:{config.Port}/");
    }

    public async Task RunAsync(CancellationToken ct)
    {
        _listener.Start();
        Log.Write($"RDP Launcher host helper {Version} listening on port {_config.Port}");
        using var reg = ct.Register(() => { try { _listener.Stop(); } catch { } });
        while (!ct.IsCancellationRequested)
        {
            HttpListenerContext ctx;
            try { ctx = await _listener.GetContextAsync(); }
            catch when (ct.IsCancellationRequested) { break; }
            catch (HttpListenerException) when (ct.IsCancellationRequested) { break; }
            _ = Task.Run(() => HandleAsync(ctx));
        }
    }

    private async Task HandleAsync(HttpListenerContext ctx)
    {
        var req = ctx.Request;
        var path = req.Url?.AbsolutePath ?? "/";
        try
        {
            byte[] body;
            using (var ms = new MemoryStream())
            {
                // Requests are tiny; refuse anything large.
                var buffer = new byte[4096];
                int read;
                while ((read = await req.InputStream.ReadAsync(buffer)) > 0)
                {
                    ms.Write(buffer, 0, read);
                    if (ms.Length > 16 * 1024) { await ReplyAsync(ctx, 413, Fail("request too large")); return; }
                }
                body = ms.ToArray();
            }

            if (!HelperProtocol.Verify(_config.Key, req.HttpMethod, path,
                    req.Headers[HelperProtocol.TimeHeader], req.Headers[HelperProtocol.NonceHeader],
                    req.Headers[HelperProtocol.SignatureHeader], body.Length == 0 ? null : body,
                    DateTimeOffset.UtcNow, _guard, out var error))
            {
                Log.Write($"Rejected {req.HttpMethod} {path} from {req.RemoteEndPoint}: {error}");
                await ReplyAsync(ctx, 401, Fail(error));
                return;
            }

            switch (req.HttpMethod, path)
            {
                case ("GET", "/v1/status"):
                    await ReplyAsync(ctx, 200, new HelperStatus
                    {
                        Version = Version,
                        Machine = Environment.MachineName,
                        Sessions = _listSessions(),
                    });
                    break;

                case ("POST", "/v1/leave-unlocked"):
                    var request = body.Length == 0 ? new LeaveUnlockedRequest()
                        : JsonSerializer.Deserialize<LeaveUnlockedRequest>(body, Json.Options) ?? new();
                    var session = SessionPicker.Pick(_listSessions(), request.User, out var reason);
                    if (session is null)
                    {
                        await ReplyAsync(ctx, 409, Fail(reason));
                        break;
                    }
                    Log.Write($"Leave unlocked: session {session.Id} ({session.User}, {reason}) requested by {req.RemoteEndPoint}");
                    await ReplyAsync(ctx, 202, new LeaveUnlockedResponse
                    {
                        Ok = true,
                        SessionId = session.Id,
                        Message = $"Moving {session.User}'s session to the computer's own screen.",
                    });
                    // Reply first: moving the session ends the client's RDP connection.
                    await Task.Delay(750);
                    _moveToConsole(session.Id);
                    break;

                default:
                    await ReplyAsync(ctx, 404, Fail("unknown endpoint"));
                    break;
            }
        }
        catch (Exception ex)
        {
            Log.Write($"Error handling {path}: {ex.Message}");
            try { await ReplyAsync(ctx, 500, Fail(ex.Message)); } catch { }
        }
    }

    private static LeaveUnlockedResponse Fail(string message) => new() { Ok = false, Message = message };

    private static async Task ReplyAsync(HttpListenerContext ctx, int status, object payload)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(payload, payload.GetType(), Json.Options);
        ctx.Response.StatusCode = status;
        ctx.Response.ContentType = "application/json";
        ctx.Response.ContentLength64 = bytes.Length;
        await ctx.Response.OutputStream.WriteAsync(bytes);
        ctx.Response.Close();
    }

    /// <summary>Runs "tscon &lt;id&gt; /dest:console". Needs SYSTEM (the helper runs as SYSTEM).</summary>
    public static void TsconToConsole(int sessionId)
    {
        var tscon = Path.Combine(Environment.SystemDirectory, "tscon.exe");
        var psi = new ProcessStartInfo(tscon, $"{sessionId} /dest:console")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        using var p = Process.Start(psi) ?? throw new InvalidOperationException("Could not start tscon.exe");
        var output = (p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd()).Trim();
        p.WaitForExit(15000);
        Log.Write($"tscon {sessionId} /dest:console exited {p.ExitCode}{(output.Length > 0 ? ": " + output : "")}");
    }
}
