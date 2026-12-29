using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SteamKit2;
using SteamKit2.Discovery;

namespace ValleyDuo.Services;

/// <summary>
/// Resilient Steam CM connector for Android.
/// Fetches fresh live Steam CM server endpoints over HTTPS via SteamDirectory, enables both
/// WebSocket and TCP transports, and automatically rotates across multiple CM servers on transient
/// disconnects instead of failing on the very first server attempt.
/// </summary>
public sealed class ResilientSteamSession : IDisposable
{
    public SteamClient Client { get; }
    public CallbackManager Callbacks { get; }
    public SteamUser User { get; }
    public SteamApps Apps { get; }
    public SteamContent Content { get; }
    public SteamUnifiedMessages Unified { get; }

    private readonly CancellationTokenSource _pumpCts;
    private readonly Task _pumpTask;
    private volatile bool _disposing;

    private ResilientSteamSession(SteamClient client, CallbackManager callbacks, Task pumpTask, CancellationTokenSource pumpCts)
    {
        Client = client;
        Callbacks = callbacks;
        User = client.GetHandler<SteamUser>()!;
        Apps = client.GetHandler<SteamApps>()!;
        Content = client.GetHandler<SteamContent>()!;
        Unified = client.GetHandler<SteamUnifiedMessages>()!;
        _pumpTask = pumpTask;
        _pumpCts = pumpCts;
    }

    /// <summary>Connects to Steam with live CM discovery, TCP + WebSocket fallback, and multi-server retries.</summary>
    public static async Task<ResilientSteamSession> ConnectAsync(Action<string>? onStatus = null, CancellationToken ct = default)
    {
        var cfg = SteamConfiguration.Create(b =>
            b.WithProtocolTypes(ProtocolTypes.WebSocket | ProtocolTypes.Tcp)
             .WithConnectionTimeout(TimeSpan.FromSeconds(10)));

        // Fetch fresh live CM servers from Steam Web API over HTTPS (avoids stale hardcoded CMs on Android!)
        IReadOnlyCollection<ServerRecord> cmServers = Array.Empty<ServerRecord>();
        try
        {
            onStatus?.Invoke("Discovering live Steam servers...");
            cmServers = await SteamDirectory.LoadAsync(cfg, 0, ct);
        }
        catch (Exception ex)
        {
            Android.Util.Log.Warn("ValleyDuo.Steam", $"SteamDirectory.LoadAsync warning: {ex.Message}");
        }

        // Prioritize WebSocket servers first, then TCP servers as reliable fallback
        var candidates = cmServers
            .OrderByDescending(s => s.ProtocolTypes.HasFlag(ProtocolTypes.WebSocket))
            .Take(8)
            .ToList();

        Exception? lastError = null;
        int maxAttempts = Math.Max(4, Math.Min(6, candidates.Count));

        for (int attempt = 0; attempt < maxAttempts; attempt++)
        {
            ct.ThrowIfCancellationRequested();
            ServerRecord? targetServer = attempt < candidates.Count ? candidates[attempt] : null;
            string protoLabel = targetServer?.ProtocolTypes.HasFlag(ProtocolTypes.WebSocket) == true ? "WebSocket" : "TCP";
            onStatus?.Invoke(attempt == 0
                ? "Connecting to Steam..."
                : $"Trying Steam server #{attempt + 1} ({protoLabel})...");

            var attemptCfg = attempt >= 2
                ? SteamConfiguration.Create(b => b.WithProtocolTypes(ProtocolTypes.Tcp).WithConnectionTimeout(TimeSpan.FromSeconds(10)))
                : cfg;

            var client = new SteamClient(attemptCfg);
            var callbacks = new CallbackManager(client);
            var connectedTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

            callbacks.Subscribe<SteamClient.ConnectedCallback>(_ => connectedTcs.TrySetResult(true));
            callbacks.Subscribe<SteamClient.DisconnectedCallback>(cb =>
            {
                if (!connectedTcs.Task.IsCompleted)
                    connectedTcs.TrySetResult(false);
            });

            var pumpCts = new CancellationTokenSource();
            var pumpTask = Task.Run(() =>
            {
                while (!pumpCts.Token.IsCancellationRequested)
                    callbacks.RunWaitCallbacks(TimeSpan.FromMilliseconds(80));
            }, pumpCts.Token);

            try
            {
                if (targetServer != null && attempt < 2)
                    client.Connect(targetServer);
                else
                    client.Connect();

                bool connected = await connectedTcs.Task.WaitAsync(TimeSpan.FromSeconds(12), ct);
                if (connected)
                {
                    var session = new ResilientSteamSession(client, callbacks, pumpTask, pumpCts);
                    // Auto-reconnect on transient mid-session drops (e.g. switching to Steam Mobile app to approve!)
                    callbacks.Subscribe<SteamClient.DisconnectedCallback>(cb =>
                    {
                        if (!session._disposing && !cb.UserInitiated)
                        {
                            try { client.Connect(); } catch { }
                        }
                    });
                    return session;
                }

                lastError = new Exception($"Steam server closed connection during handshake (attempt {attempt + 1}).");
            }
            catch (TimeoutException)
            {
                lastError = new Exception($"Timed out connecting to Steam server (attempt {attempt + 1}).");
            }
            catch (OperationCanceledException)
            {
                pumpCts.Cancel();
                try { client.Disconnect(); } catch { }
                throw;
            }
            catch (Exception ex)
            {
                lastError = ex;
            }

            pumpCts.Cancel();
            try { client.Disconnect(); } catch { }
            try { await pumpTask; } catch { }
            pumpCts.Dispose();
        }

        throw new Exception($"Could not connect to Steam servers after {maxAttempts} attempts. Check your Wi-Fi/internet connection. ({lastError?.Message})");
    }

    public static async Task<ResilientSteamSession> ConnectAndLogOnAsync(Action<string>? onStatus = null, CancellationToken ct = default)
    {
        if (!SteamAuthService.IsSignedIn)
            throw new InvalidOperationException("Please sign in with Steam first.");

        var session = await ConnectAsync(onStatus, ct);
        try
        {
            var loggedOnTcs = new TaskCompletionSource<SteamUser.LoggedOnCallback>(TaskCreationOptions.RunContinuationsAsynchronously);
            session.Callbacks.Subscribe<SteamUser.LoggedOnCallback>(cb => loggedOnTcs.TrySetResult(cb));

            onStatus?.Invoke($"Signing in as {ConfigManager.Current.SteamAccountName}...");
            session.User.LogOn(new SteamUser.LogOnDetails
            {
                Username = ConfigManager.Current.SteamAccountName,
                AccessToken = ConfigManager.Current.SteamRefreshToken,
                ShouldRememberPassword = true
            });

            var logon = await loggedOnTcs.Task.WaitAsync(TimeSpan.FromSeconds(25), ct);
            if (logon.Result != EResult.OK)
                throw new Exception($"Steam session expired or failed ({logon.Result}). Please sign in again.");

            return session;
        }
        catch
        {
            session.Dispose();
            throw;
        }
    }

    public void Dispose()
    {
        _disposing = true;
        _pumpCts.Cancel();
        try { Client.Disconnect(); } catch { }
        try { _pumpTask.Wait(1200); } catch { }
        _pumpCts.Dispose();
    }
}
