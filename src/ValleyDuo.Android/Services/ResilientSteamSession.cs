using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using SteamKit2;
using SteamKit2.Discovery;

namespace ValleyDuo.Services;

/// <summary>
/// Resilient Steam CM connector engineered specifically for .NET 10 Android:
/// 1. Uses SocketsHttpHandler for HttpClientPurpose.CMWebSocket!
///    (Android's default AndroidMessageHandler / HttpURLConnection CANNOT perform .NET ClientWebSocket
///    upgrades via ConnectAsync(uri, invoker, ct), which caused SteamKit2 3.x WebSocket connects to fail.)
/// 2. Uses Android's native HttpClient for WebAPI & CDN HTTPS requests.
/// 3. Fetches live CM servers via SteamDirectory.LoadAsync(cfg, maxNumServers: 20, ct) with a direct
///    HTTPS JSON fallback to api.steampowered.com/ISteamDirectory/GetCMListForConnect/v1/.
/// 4. Prioritizes port 443 WebSocket CMs first (never blocked by Wi-Fi firewalls), then 27018 WS, then TCP.
/// 5. Captures SteamKit2 DebugLog diagnostics if an attempt fails.
/// </summary>
public sealed class ResilientSteamSession : IDisposable
{
    private static readonly HttpClient FallbackHttp = new() { Timeout = TimeSpan.FromSeconds(12) };
    private static volatile string _lastSteamKitDebug = "";
    private static int _debugListenerRegistered;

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

    private static void EnsureDebugListener()
    {
        if (Interlocked.Exchange(ref _debugListenerRegistered, 1) != 0) return;
        DebugLog.Enabled = true;
        DebugLog.AddListener((category, msg) =>
        {
            if (category is "WebSocketContext" or "WebSocketConnection" or "TcpConnection" or "CMClient")
            {
                _lastSteamKitDebug = $"[{category}] {msg}";
                Android.Util.Log.Debug("ValleyDuo.Steam", _lastSteamKitDebug);
            }
        });
    }

    /// <summary>
    /// Creates an Android-compatible SteamConfiguration:
    /// - CMWebSocket MUST use SocketsHttpHandler so ClientWebSocket.ConnectAsync(uri, invoker) succeeds on Android!
    /// - WebAPI & CDN use standard HttpClient (AndroidMessageHandler).
    /// </summary>
    public static SteamConfiguration CreateAndroidSteamConfig(ProtocolTypes protocols = ProtocolTypes.WebSocket | ProtocolTypes.Tcp)
    {
        return SteamConfiguration.Create(b =>
            b.WithProtocolTypes(protocols)
             .WithConnectionTimeout(TimeSpan.FromSeconds(12))
             .WithHttpClientFactory(purpose =>
             {
                 HttpClient client = purpose == HttpClientPurpose.CMWebSocket
                     ? new HttpClient(new SocketsHttpHandler
                     {
                         ConnectTimeout = TimeSpan.FromSeconds(10),
                         PooledConnectionLifetime = TimeSpan.FromMinutes(2),
                         UseProxy = false
                     })
                     : new HttpClient();
                 client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("SteamKit", "3.4.0"));
                 return client;
             }));
    }

    public static async Task<ResilientSteamSession> ConnectAsync(Action<string>? onStatus = null, CancellationToken ct = default)
    {
        EnsureDebugListener();
        _lastSteamKitDebug = "";

        var cfg = CreateAndroidSteamConfig(ProtocolTypes.WebSocket | ProtocolTypes.Tcp);

        // 1. Discover fresh live CM servers (requesting 20 — NEVER 0!)
        var candidates = new List<ServerRecord>();
        onStatus?.Invoke("Discovering live Steam servers...");

        try
        {
            var dirServers = await SteamDirectory.LoadAsync(cfg, 20, ct);
            if (dirServers != null && dirServers.Count > 0)
                candidates.AddRange(dirServers);
        }
        catch (Exception ex)
        {
            Android.Util.Log.Warn("ValleyDuo.Steam", $"SteamDirectory.LoadAsync failed: {ex.Message}");
        }

        // Direct HTTPS JSON fallback if SteamDirectory returned empty
        if (candidates.Count == 0)
        {
            try
            {
                var direct = await FetchCmServersDirectAsync(ct);
                candidates.AddRange(direct);
            }
            catch (Exception ex)
            {
                Android.Util.Log.Warn("ValleyDuo.Steam", $"Direct CM fetch failed: {ex.Message}");
            }
        }

        // Prioritize WebSocket :443 first (passes every router/firewall), then other WebSocket CMs, then TCP
        var ordered = candidates
            .OrderByDescending(s => s.ProtocolTypes.HasFlag(ProtocolTypes.WebSocket))
            .ThenByDescending(s => s.GetHost().EndsWith(":443", StringComparison.Ordinal) || (s.EndPoint is System.Net.DnsEndPoint dep && dep.Port == 443))
            .Take(8)
            .ToList();

        Exception? lastError = null;
        int maxAttempts = Math.Max(4, Math.Min(6, ordered.Count));

        for (int attempt = 0; attempt < maxAttempts; attempt++)
        {
            ct.ThrowIfCancellationRequested();
            ServerRecord? targetServer = attempt < ordered.Count ? ordered[attempt] : null;
            bool isWs = targetServer == null || targetServer.ProtocolTypes.HasFlag(ProtocolTypes.WebSocket);
            string protoLabel = isWs ? "WebSocket" : "TCP";
            onStatus?.Invoke(attempt == 0
                ? $"Connecting to Steam ({protoLabel})..."
                : $"Trying Steam server #{attempt + 1} ({protoLabel})...");

            var attemptCfg = CreateAndroidSteamConfig(isWs ? ProtocolTypes.WebSocket : ProtocolTypes.Tcp);
            var client = new SteamClient(attemptCfg);
            var callbacks = new CallbackManager(client);
            var connectedTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

            callbacks.Subscribe<SteamClient.ConnectedCallback>(_ => connectedTcs.TrySetResult(true));
            callbacks.Subscribe<SteamClient.DisconnectedCallback>(_ =>
            {
                if (!connectedTcs.Task.IsCompleted)
                    connectedTcs.TrySetResult(false);
            });

            var pumpCts = new CancellationTokenSource();
            var pumpTask = Task.Run(() =>
            {
                while (!pumpCts.Token.IsCancellationRequested)
                    callbacks.RunWaitCallbacks(TimeSpan.FromMilliseconds(60));
            }, pumpCts.Token);

            try
            {
                _lastSteamKitDebug = "";
                if (targetServer != null)
                    client.Connect(targetServer);
                else
                    client.Connect();

                bool connected = await connectedTcs.Task.WaitAsync(TimeSpan.FromSeconds(14), ct);
                if (connected)
                {
                    var session = new ResilientSteamSession(client, callbacks, pumpTask, pumpCts);
                    // Auto-reconnect on transient mid-session drops (e.g. switching to Steam Mobile app to approve!)
                    callbacks.Subscribe<SteamClient.DisconnectedCallback>(cb =>
                    {
                        if (!session._disposing && !cb.UserInitiated)
                        {
                            try { client.Connect(targetServer); } catch { }
                        }
                    });
                    return session;
                }

                var detail = string.IsNullOrWhiteSpace(_lastSteamKitDebug)
                    ? $"handshake closed on attempt {attempt + 1}"
                    : _lastSteamKitDebug;
                lastError = new Exception(detail);
            }
            catch (TimeoutException)
            {
                lastError = new Exception($"timed out on attempt {attempt + 1} ({_lastSteamKitDebug})");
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

        throw new Exception($"Could not connect to Steam after {maxAttempts} attempts ({ordered.Count} servers discovered). Detail: {lastError?.Message}");
    }

    private static async Task<List<ServerRecord>> FetchCmServersDirectAsync(CancellationToken ct)
    {
        var list = new List<ServerRecord>();
        var json = await FallbackHttp.GetStringAsync(
            "https://api.steampowered.com/ISteamDirectory/GetCMListForConnect/v1/?cellid=0&maxcount=20", ct);
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.TryGetProperty("response", out var resp) &&
            resp.TryGetProperty("serverlist", out var arr) &&
            arr.ValueKind == JsonValueKind.Array)
        {
            foreach (var el in arr.EnumerateArray())
            {
                var ep = el.TryGetProperty("endpoint", out var eProp) ? eProp.GetString() : null;
                var type = el.TryGetProperty("type", out var tProp) ? tProp.GetString() : null;
                if (string.IsNullOrWhiteSpace(ep)) continue;

                if (string.Equals(type, "websockets", StringComparison.OrdinalIgnoreCase))
                {
                    list.Add(ServerRecord.CreateWebSocketServer(ep));
                }
                else if (ServerRecord.TryCreateSocketServer(ep, out var tcpRec) && tcpRec != null)
                {
                    list.Add(tcpRec);
                }
            }
        }
        return list;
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
