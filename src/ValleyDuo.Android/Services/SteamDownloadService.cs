using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using SteamKit2;
using SteamKit2.CDN;

namespace ValleyDuo.Services;

public sealed class SteamBranchInfo
{
    public string Name { get; set; } = "public";
    public long BuildId { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }
    public bool PasswordRequired { get; set; }
}

public sealed class SteamDownloadProgress
{
    public long DownloadedBytes { get; set; }
    public long TotalBytes { get; set; }
    public double SpeedBytesPerSec { get; set; }
    public int CompletedFiles { get; set; }
    public int TotalFiles { get; set; }
    public string CurrentFile { get; set; } = "";
    public string StatusMessage { get; set; } = "";
    public int Percent => TotalBytes > 0 ? (int)Math.Clamp(DownloadedBytes * 100L / TotalBytes, 0, 100) : 0;
}

/// <summary>
/// Production-grade SteamKit2 DepotDownloader for Desktop Stardew Valley (AppID 413150).
/// Features:
/// - Reuses saved Steam session (from Credentials or QR/App login)
/// - Branch discovery (public, compatibility, etc.)
/// - Weighted CDN server rotation + automatic HTTP 403 CDN auth token retry
/// - Safe 0-byte file handling, SHA-1 delta resume/verification, and concurrent chunk downloads
/// </summary>
public sealed class SteamDownloadService
{
    public const uint StardewAppId = 413150;
    private const int MaxConcurrentChunks = 6;
    private const int MaxRetries = 5;

    private static readonly HashSet<string> RequiredRootFiles = new(StringComparer.OrdinalIgnoreCase)
    {
        "Stardew Valley.dll",
        "StardewValley.GameData.dll",
        "xTile.dll",
        "BmFont.dll",
        "Lidgren.Network.dll",
        "MonoGame.Framework.dll",
        "Stardew Valley.deps.json"
    };

    public async Task<List<SteamBranchInfo>> FetchBranchesAsync(CancellationToken ct = default)
    {
        using var conn = await ConnectLoggedInAsync(ct);
        var appInfo = await GetAppInfoAsync(conn.Apps, StardewAppId, ct);
        if (appInfo == null) return new() { new SteamBranchInfo { Name = "public" } };

        var branches = new List<SteamBranchInfo>();
        var branchesKv = appInfo.KeyValues["depots"]["branches"];
        if (branchesKv != KeyValue.Invalid)
        {
            foreach (var child in branchesKv.Children)
            {
                if (string.IsNullOrWhiteSpace(child.Name)) continue;
                bool pwdReq = child["pwdrequired"].AsBoolean();
                if (pwdReq) continue; // skip password-locked internal dev branches
                long buildId = child["buildid"].AsLong();
                long timeUpd = child["timeupdated"].AsLong();
                branches.Add(new SteamBranchInfo
                {
                    Name = child.Name,
                    BuildId = buildId,
                    PasswordRequired = pwdReq,
                    UpdatedAt = timeUpd > 0 ? DateTimeOffset.FromUnixTimeSeconds(timeUpd) : null
                });
            }
        }

        if (branches.Count == 0)
            branches.Add(new SteamBranchInfo { Name = "public" });

        return branches
            .OrderByDescending(b => b.Name.Equals("public", StringComparison.OrdinalIgnoreCase))
            .ThenByDescending(b => b.UpdatedAt ?? DateTimeOffset.MinValue)
            .ToList();
    }

    public async Task DownloadStardewValleyAsync(
        string branch,
        IProgress<SteamDownloadProgress> progress,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(branch)) branch = "public";
        AppPaths.EnsureDirectories();

        Report(progress, $"Connecting to Steam as {SteamAuthService.SignedInAccount}...");
        using var conn = await ConnectLoggedInAsync(ct);

        Report(progress, $"Fetching Stardew Valley (413150 / {branch}) depot info...");
        var appInfo = await GetAppInfoAsync(conn.Apps, StardewAppId, ct)
            ?? throw new Exception("Failed to fetch Stardew Valley app info. Make sure this Steam account owns Stardew Valley.");

        var depots = await ParseWindowsDepotsAsync(conn.Apps, appInfo.KeyValues["depots"], branch, ct);
        if (depots.Count == 0)
            throw new Exception($"No downloadable PC/Desktop depots found for branch '{branch}'.");

        Report(progress, "Selecting fastest Steam CDN servers...");
        var allServers = await ContentServerDirectoryService.LoadAsync(conn.Client.Configuration, ct);
        var servers = (allServers ?? Array.Empty<Server>())
            .Where(s => s.Type == "SteamCache" || s.Type == "CDN")
            .OrderBy(s => s.WeightedLoad)
            .ToList();
        if (servers.Count == 0)
            servers = (await conn.Content.GetServersForSteamPipe()).ToList();
        if (servers.Count == 0)
            throw new Exception("No Steam CDN servers are reachable right now.");

        using var cdnClient = new Client(conn.Client);
        var authTokenCache = new ConcurrentDictionary<(uint DepotId, string Host), string?>();
        int serverIdx = 0;
        Server NextServer() => servers[(Interlocked.Increment(ref serverIdx) & 0x7FFFFFFF) % servers.Count];

        async Task<string?> GetAuthTokenAsync(uint depotId, Server srv)
        {
            var key = (depotId, srv.Host!);
            if (authTokenCache.TryGetValue(key, out var cached)) return cached;
            var res = await conn.Content.GetCDNAuthToken(StardewAppId, depotId, srv.Host!);
            var tok = res.Result == EResult.OK ? res.Token : null;
            authTokenCache[key] = tok;
            return tok;
        }

        // Download & filter manifests
        var allFiles = new List<(uint DepotId, byte[] DepotKey, DepotManifest.FileData File)>();
        long totalBytes = 0;

        foreach (var (depotId, manifestId) in depots)
        {
            ct.ThrowIfCancellationRequested();
            Report(progress, $"Requesting depot {depotId} key & manifest...");

            var keyResult = await conn.Apps.GetDepotDecryptionKey(depotId, StardewAppId);
            if (keyResult.Result != EResult.OK)
                throw new Exception($"Cannot access depot {depotId} ({keyResult.Result}). Verify this Steam account owns PC Stardew Valley.");

            var manifestCode = await conn.Content.GetManifestRequestCode(depotId, StardewAppId, manifestId, branch);
            if (manifestCode == 0)
                throw new Exception($"Steam denied manifest request code for depot {depotId}. Ensure this account owns Stardew Valley.");

            DepotManifest? manifest = null;
            Exception? lastManifestEx = null;
            for (int attempt = 0; attempt < MaxRetries && manifest == null; attempt++)
            {
                ct.ThrowIfCancellationRequested();
                var srv = NextServer();
                try
                {
                    manifest = await cdnClient.DownloadManifestAsync(depotId, manifestId, manifestCode, srv, keyResult.DepotKey);
                }
                catch (SteamKitWebRequestException ex) when (ex.StatusCode == HttpStatusCode.Forbidden || ex.StatusCode == HttpStatusCode.Unauthorized)
                {
                    var tok = await GetAuthTokenAsync(depotId, srv);
                    if (!string.IsNullOrEmpty(tok))
                        manifest = await cdnClient.DownloadManifestAsync(depotId, manifestId, manifestCode, srv, keyResult.DepotKey, cdnAuthToken: tok);
                    else
                        lastManifestEx = ex;
                }
                catch (Exception ex)
                {
                    lastManifestEx = ex;
                    await Task.Delay(300 * (attempt + 1), ct);
                }
            }

            if (manifest == null)
                throw new Exception($"Failed to download manifest for depot {depotId}: {lastManifestEx?.Message}");

            foreach (var file in manifest.Files ?? Enumerable.Empty<DepotManifest.FileData>())
            {
                if (file.Flags.HasFlag(EDepotFileFlag.Directory)) continue;
                var norm = file.FileName.Replace('\\', '/');
                if (ShouldDownloadFile(norm))
                {
                    allFiles.Add((depotId, keyResult.DepotKey!, file));
                    totalBytes += (long)file.TotalSize;
                }
            }
        }

        if (allFiles.Count == 0)
            throw new Exception("Depot manifest contained no Stardew Valley PC files.");

        var sw = Stopwatch.StartNew();
        long downloadedBytes = 0;
        long bytesDownloadedThisSession = 0;
        int completedFiles = 0;
        using var sem = new SemaphoreSlim(MaxConcurrentChunks);

        foreach (var (depotId, depotKey, file) in allFiles)
        {
            ct.ThrowIfCancellationRequested();
            var relPath = file.FileName.Replace('\\', Path.DirectorySeparatorChar);
            var destPath = Path.Combine(AppPaths.GameFiles, relPath);
            Directory.CreateDirectory(Path.GetDirectoryName(destPath)!);

            // Handle 0-byte files cleanly
            if (file.TotalSize == 0 || file.Chunks == null || file.Chunks.Count == 0)
            {
                if (!File.Exists(destPath)) File.WriteAllBytes(destPath, Array.Empty<byte>());
                completedFiles++;
                continue;
            }

            // Skip already-verified identical files (instant resume / verify!)
            if (File.Exists(destPath) && new FileInfo(destPath).Length == (long)file.TotalSize && file.FileHash != null)
            {
                var existingHash = await ComputeSha1Async(destPath, ct);
                if (existingHash.SequenceEqual(file.FileHash))
                {
                    downloadedBytes += (long)file.TotalSize;
                    completedFiles++;
                    if (completedFiles % 15 == 0 || completedFiles == allFiles.Count)
                    {
                        progress.Report(new SteamDownloadProgress
                        {
                            DownloadedBytes = downloadedBytes,
                            TotalBytes = totalBytes,
                            SpeedBytesPerSec = sw.Elapsed.TotalSeconds > 0.2 ? bytesDownloadedThisSession / sw.Elapsed.TotalSeconds : 0,
                            CompletedFiles = completedFiles,
                            TotalFiles = allFiles.Count,
                            CurrentFile = file.FileName,
                            StatusMessage = $"Verified {completedFiles}/{allFiles.Count} files..."
                        });
                    }
                    continue;
                }
            }

            var tmpPath = destPath + ".part";
            await using (var fs = new FileStream(tmpPath, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                fs.SetLength((long)file.TotalSize);
                var fileLock = new object();

                var chunkTasks = file.Chunks.Select(async chunk =>
                {
                    await sem.WaitAsync(ct);
                    try
                    {
                        byte[] localBuf = new byte[chunk.UncompressedLength];
                        int written = 0;
                        Exception? lastEx = null;

                        for (int attempt = 0; attempt < MaxRetries; attempt++)
                        {
                            ct.ThrowIfCancellationRequested();
                            var srv = NextServer();
                            try
                            {
                                written = await cdnClient.DownloadDepotChunkAsync(depotId, chunk, srv, localBuf, depotKey);
                                lastEx = null;
                                break;
                            }
                            catch (SteamKitWebRequestException ex) when (ex.StatusCode == HttpStatusCode.Forbidden || ex.StatusCode == HttpStatusCode.Unauthorized)
                            {
                                var tok = await GetAuthTokenAsync(depotId, srv);
                                if (!string.IsNullOrEmpty(tok))
                                {
                                    written = await cdnClient.DownloadDepotChunkAsync(depotId, chunk, srv, localBuf, depotKey, cdnAuthToken: tok);
                                    lastEx = null;
                                    break;
                                }
                                lastEx = ex;
                            }
                            catch (Exception ex)
                            {
                                lastEx = ex;
                                await Task.Delay(300 * (attempt + 1), ct);
                            }
                        }

                        if (lastEx != null) throw lastEx;

                        lock (fileLock)
                        {
                            fs.Seek((long)chunk.Offset, SeekOrigin.Begin);
                            fs.Write(localBuf, 0, written);
                        }

                        var dl = Interlocked.Add(ref downloadedBytes, written);
                        var sessionDl = Interlocked.Add(ref bytesDownloadedThisSession, written);
                        progress.Report(new SteamDownloadProgress
                        {
                            DownloadedBytes = dl,
                            TotalBytes = totalBytes,
                            SpeedBytesPerSec = sw.Elapsed.TotalSeconds > 0.2 ? sessionDl / sw.Elapsed.TotalSeconds : 0,
                            CompletedFiles = completedFiles,
                            TotalFiles = allFiles.Count,
                            CurrentFile = file.FileName,
                            StatusMessage = $"Downloading ({completedFiles}/{allFiles.Count}): {Path.GetFileName(file.FileName)}"
                        });
                    }
                    finally
                    {
                        sem.Release();
                    }
                });

                await Task.WhenAll(chunkTasks);
            }

            File.Move(tmpPath, destPath, overwrite: true);
            completedFiles++;
        }

        progress.Report(new SteamDownloadProgress
        {
            DownloadedBytes = totalBytes,
            TotalBytes = totalBytes,
            CompletedFiles = allFiles.Count,
            TotalFiles = allFiles.Count,
            StatusMessage = "Stardew Valley PC files downloaded and verified!"
        });
    }

    private sealed class LoggedInSteamSession : IDisposable
    {
        public SteamClient Client { get; }
        public SteamApps Apps { get; }
        public SteamContent Content { get; }
        private readonly CancellationTokenSource _pumpCts;
        private readonly Task _pumpTask;

        public LoggedInSteamSession(SteamClient client, SteamApps apps, SteamContent content, Task pumpTask, CancellationTokenSource pumpCts)
        {
            Client = client;
            Apps = apps;
            Content = content;
            _pumpTask = pumpTask;
            _pumpCts = pumpCts;
        }

        public void Dispose()
        {
            _pumpCts.Cancel();
            try { Client.Disconnect(); } catch { }
            try { _pumpTask.Wait(1500); } catch { }
            _pumpCts.Dispose();
        }
    }

    private static async Task<LoggedInSteamSession> ConnectLoggedInAsync(CancellationToken ct)
    {
        if (!SteamAuthService.IsSignedIn)
            throw new InvalidOperationException("Please sign in with Steam first.");

        var cfg = SteamConfiguration.Create(b => b.WithProtocolTypes(ProtocolTypes.WebSocket));
        var client = new SteamClient(cfg);
        var callbacks = new CallbackManager(client);
        var user = client.GetHandler<SteamUser>()!;
        var apps = client.GetHandler<SteamApps>()!;
        var content = client.GetHandler<SteamContent>()!;

        var connectedTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var loggedOnTcs = new TaskCompletionSource<SteamUser.LoggedOnCallback>(TaskCreationOptions.RunContinuationsAsynchronously);

        callbacks.Subscribe<SteamClient.ConnectedCallback>(_ => connectedTcs.TrySetResult(true));
        callbacks.Subscribe<SteamClient.DisconnectedCallback>(_ =>
        {
            if (!connectedTcs.Task.IsCompleted)
                connectedTcs.TrySetException(new Exception("Disconnected from Steam before connecting."));
        });
        callbacks.Subscribe<SteamUser.LoggedOnCallback>(cb => loggedOnTcs.TrySetResult(cb));

        var pumpCts = new CancellationTokenSource();
        var pumpTask = Task.Run(() =>
        {
            while (!pumpCts.Token.IsCancellationRequested)
                callbacks.RunWaitCallbacks(TimeSpan.FromMilliseconds(100));
        }, pumpCts.Token);

        try
        {
            client.Connect();
            await connectedTcs.Task.WaitAsync(TimeSpan.FromSeconds(20), ct);

            user.LogOn(new SteamUser.LogOnDetails
            {
                Username = ConfigManager.Current.SteamAccountName,
                AccessToken = ConfigManager.Current.SteamRefreshToken,
                ShouldRememberPassword = true
            });

            var logon = await loggedOnTcs.Task.WaitAsync(TimeSpan.FromSeconds(25), ct);
            if (logon.Result != EResult.OK)
                throw new Exception($"Steam sign-in expired or failed ({logon.Result}). Please sign in again.");

            return new LoggedInSteamSession(client, apps, content, pumpTask, pumpCts);
        }
        catch
        {
            pumpCts.Cancel();
            try { client.Disconnect(); } catch { }
            try { await pumpTask; } catch { }
            throw;
        }
    }

    private static async Task<SteamApps.PICSProductInfoCallback.PICSProductInfo?> GetAppInfoAsync(SteamApps apps, uint appId, CancellationToken ct)
    {
        var tokenResp = await apps.PICSGetAccessTokens(new[] { appId }, Array.Empty<uint>());
        ulong accessToken = tokenResp.AppTokens.TryGetValue(appId, out var tok) ? tok : 0;

        var picsResult = await apps.PICSGetProductInfo(
            new[] { new SteamApps.PICSRequest(appId, accessToken) },
            Array.Empty<SteamApps.PICSRequest>());

        foreach (var cb in picsResult.Results!)
        {
            if (cb.Apps.TryGetValue(appId, out var info))
                return info;
        }
        return null;
    }

    private static async Task<List<(uint DepotId, ulong ManifestId)>> ParseWindowsDepotsAsync(
        SteamApps apps,
        KeyValue depotsNode,
        string branch,
        CancellationToken ct)
    {
        var targetDepots = new List<(uint DepotId, ulong ManifestId)>();
        foreach (var child in depotsNode.Children)
        {
            if (!uint.TryParse(child.Name, out uint depotId)) continue;
            var oslist = child["config"]["oslist"].Value ?? "";
            if (!string.IsNullOrEmpty(oslist) && !oslist.Contains("windows", StringComparison.OrdinalIgnoreCase))
                continue;

            var manifests = child["manifests"];
            if (manifests == KeyValue.Invalid)
            {
                var fromAppStr = child["depotfromapp"].Value;
                if (uint.TryParse(fromAppStr, out uint otherAppId))
                {
                    var other = await GetAppInfoAsync(apps, otherAppId, ct);
                    if (other != null)
                        manifests = other.KeyValues["depots"][depotId.ToString()]["manifests"];
                }
            }
            if (manifests == KeyValue.Invalid) continue;

            var gid = manifests[branch]["gid"].Value ?? manifests["public"]["gid"].Value;
            if (ulong.TryParse(gid, out ulong manifestId))
                targetDepots.Add((depotId, manifestId));
        }
        return targetDepots;
    }

    private static bool ShouldDownloadFile(string normalizedPath)
    {
        if (normalizedPath.StartsWith("Content/", StringComparison.OrdinalIgnoreCase))
            return true;
        if (!normalizedPath.Contains('/') && RequiredRootFiles.Contains(normalizedPath))
            return true;
        return false;
    }

    private static async Task<byte[]> ComputeSha1Async(string path, CancellationToken ct)
    {
        await using var fs = File.OpenRead(path);
        using var sha1 = SHA1.Create();
        return await sha1.ComputeHashAsync(fs, ct);
    }

    private static void Report(IProgress<SteamDownloadProgress> progress, string message)
        => progress.Report(new SteamDownloadProgress { StatusMessage = message });
}
