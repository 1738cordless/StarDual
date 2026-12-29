using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using SteamKit2;
using SteamKit2.Authentication;
using SteamKit2.CDN;

namespace ValleyDuo.Services;

public sealed class SteamDownloadProgress
{
    public long DownloadedBytes { get; set; }
    public long TotalBytes { get; set; }
    public int CompletedFiles { get; set; }
    public int TotalFiles { get; set; }
    public string CurrentFile { get; set; } = "";
    public string StatusMessage { get; set; } = "";
    public int Percent => TotalBytes > 0 ? (int)Math.Clamp(DownloadedBytes * 100L / TotalBytes, 0, 100) : 0;
}

/// <summary>
/// Direct in-app Steam Login (2FA / Steam Guard / Mobile App Approval) and
/// concurrent DepotDownloader for Stardew Valley PC (AppID 413150) using SteamKit2.
/// Filters out unneeded Windows/Linux native runtimes and downloads only the exact
/// managed DLLs + Content/ folder required by Valley Duo and SMAPI.
/// </summary>
public sealed class SteamDownloadService
{
    public const uint StardewAppId = 413150;
    private const int MaxConcurrentChunks = 6;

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

    private sealed class InteractiveAuthenticator : IAuthenticator
    {
        private readonly Func<string, bool, Task<string>> _codePrompt;
        private readonly Action<string> _status;

        public InteractiveAuthenticator(Func<string, bool, Task<string>> codePrompt, Action<string> status)
        {
            _codePrompt = codePrompt;
            _status = status;
        }

        public Task<string> GetDeviceCodeAsync(bool previousCodeWasIncorrect)
        {
            _status("Enter your Steam Guard Mobile Authenticator code...");
            return _codePrompt("Enter Steam Guard 2FA code from your authenticator app:", previousCodeWasIncorrect);
        }

        public Task<string> GetEmailCodeAsync(string email, bool previousCodeWasIncorrect)
        {
            _status($"Enter the Steam Guard code sent to {email}...");
            return _codePrompt($"Enter the Steam Guard code emailed to {email}:", previousCodeWasIncorrect);
        }

        public Task<bool> AcceptDeviceConfirmationAsync()
        {
            _status("Approve this login in your Steam Mobile app...");
            return Task.FromResult(true);
        }
    }

    public async Task DownloadStardewValleyAsync(
        string username,
        string password,
        Func<string, bool, Task<string>> prompt2FaCode,
        IProgress<SteamDownloadProgress> progress,
        CancellationToken ct = default)
    {
        AppPaths.EnsureDirectories();
        var cfg = SteamConfiguration.Create(b => b.WithProtocolTypes(ProtocolTypes.WebSocket));
        var client = new SteamClient(cfg);
        var callbacks = new CallbackManager(client);
        var steamUser = client.GetHandler<SteamUser>()!;
        var steamApps = client.GetHandler<SteamApps>()!;
        var steamContent = client.GetHandler<SteamContent>()!;

        var connectedTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var loggedOnTcs = new TaskCompletionSource<SteamUser.LoggedOnCallback>(TaskCreationOptions.RunContinuationsAsynchronously);

        callbacks.Subscribe<SteamClient.ConnectedCallback>(_ => connectedTcs.TrySetResult(true));
        callbacks.Subscribe<SteamClient.DisconnectedCallback>(_ =>
        {
            if (!connectedTcs.Task.IsCompleted)
                connectedTcs.TrySetException(new Exception("Disconnected from Steam before connecting."));
        });
        callbacks.Subscribe<SteamUser.LoggedOnCallback>(cb => loggedOnTcs.TrySetResult(cb));

        using var ctsPump = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var pumpTask = Task.Run(() =>
        {
            while (!ctsPump.Token.IsCancellationRequested)
                callbacks.RunWaitCallbacks(TimeSpan.FromMilliseconds(150));
        }, ctsPump.Token);

        try
        {
            Report(progress, "Connecting to Steam...");
            client.Connect();
            await connectedTcs.Task.WaitAsync(TimeSpan.FromSeconds(20), ct);

            string accountName = username.Trim();
            string refreshToken = ConfigManager.Current.SteamRefreshToken;
            string guardData = ConfigManager.Current.SteamGuardData;

            bool useSavedToken = !string.IsNullOrWhiteSpace(refreshToken)
                && string.IsNullOrWhiteSpace(password)
                && accountName.Equals(ConfigManager.Current.SteamAccountName, StringComparison.OrdinalIgnoreCase);

            if (!useSavedToken)
            {
                Report(progress, "Authenticating with Steam...");
                var authSession = await client.Authentication.BeginAuthSessionViaCredentialsAsync(new AuthSessionDetails
                {
                    Username = accountName,
                    Password = password,
                    IsPersistentSession = true,
                    GuardData = string.IsNullOrWhiteSpace(guardData) ? null : guardData,
                    Authenticator = new InteractiveAuthenticator(prompt2FaCode, msg => Report(progress, msg))
                });

                var pollResult = await authSession.PollingWaitForResultAsync(ct);
                accountName = pollResult.AccountName;
                refreshToken = pollResult.RefreshToken;
                if (!string.IsNullOrWhiteSpace(pollResult.NewGuardData))
                    guardData = pollResult.NewGuardData;

                ConfigManager.Current.SteamAccountName = accountName;
                ConfigManager.Current.SteamRefreshToken = refreshToken;
                ConfigManager.Current.SteamGuardData = guardData;
                ConfigManager.Save();
            }

            Report(progress, $"Signing in as {accountName}...");
            steamUser.LogOn(new SteamUser.LogOnDetails
            {
                Username = accountName,
                AccessToken = refreshToken,
                ShouldRememberPassword = true
            });

            var logon = await loggedOnTcs.Task.WaitAsync(TimeSpan.FromSeconds(25), ct);
            if (logon.Result != EResult.OK)
                throw new Exception($"Steam sign-in failed: {logon.Result}");

            Report(progress, "Fetching Stardew Valley (413150) depot info...");
            var tokenResp = await steamApps.PICSGetAccessTokens(new[] { StardewAppId }, Array.Empty<uint>());
            ulong accessToken = tokenResp.AppTokens.TryGetValue(StardewAppId, out var tok) ? tok : 0;

            var picsResult = await steamApps.PICSGetProductInfo(
                new[] { new SteamApps.PICSRequest(StardewAppId, accessToken) },
                Array.Empty<SteamApps.PICSRequest>());

            SteamApps.PICSProductInfoCallback.PICSProductInfo? appInfo = null;
            foreach (var cb in picsResult.Results!)
            {
                if (cb.Apps.TryGetValue(StardewAppId, out var info))
                {
                    appInfo = info;
                    break;
                }
            }

            if (appInfo == null)
                throw new Exception("Unable to fetch Stardew Valley product info. Verify this Steam account owns Stardew Valley.");

            // Pick the Windows/PC desktop depot (413151) or fallback to any matching non-macOS depot
            var depotsNode = appInfo.KeyValues["depots"];
            var targetDepots = new List<(uint DepotId, ulong ManifestId)>();

            foreach (var child in depotsNode.Children)
            {
                if (!uint.TryParse(child.Name, out uint depotId)) continue;
                var oslist = child["config"]["oslist"].Value ?? "";
                // Skip macOS-only depots; prefer Windows or cross-platform depots
                if (!string.IsNullOrEmpty(oslist) && !oslist.Contains("windows", StringComparison.OrdinalIgnoreCase))
                    continue;
                var manifestStr = child["manifests"]["public"]["gid"].Value;
                if (ulong.TryParse(manifestStr, out ulong manifestId))
                    targetDepots.Add((depotId, manifestId));
            }

            if (targetDepots.Count == 0)
                throw new Exception("No Windows/Desktop Stardew Valley depot found for this account.");

            var servers = (await steamContent.GetServersForSteamPipe()).ToList();
            if (servers.Count == 0)
                throw new Exception("No Steam CDN servers available.");

            using var cdnClient = new Client(client);

            // Download & filter manifests
            var allFiles = new List<(uint DepotId, byte[] DepotKey, DepotManifest.FileData File)>();
            long totalBytes = 0;

            foreach (var (depotId, manifestId) in targetDepots)
            {
                ct.ThrowIfCancellationRequested();
                Report(progress, $"Requesting depot {depotId} key & manifest...");

                var keyResult = await steamApps.GetDepotDecryptionKey(depotId, StardewAppId);
                if (keyResult.Result != EResult.OK)
                    throw new Exception($"Cannot access depot {depotId} ({keyResult.Result}). Make sure this Steam account owns Stardew Valley.");

                var manifestCode = await steamContent.GetManifestRequestCode(depotId, StardewAppId, manifestId, "public");
                var server = servers[0];
                var manifest = await cdnClient.DownloadManifestAsync(depotId, manifestId, manifestCode, server, keyResult.DepotKey);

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
                throw new Exception("Depot manifest contained no Stardew Valley files.");

            Report(progress, $"Downloading {allFiles.Count} game files ({totalBytes / (1024.0 * 1024.0):F1} MB)...");
            long downloadedBytes = 0;
            int completedFiles = 0;
            int serverIdx = 0;
            using var sem = new SemaphoreSlim(MaxConcurrentChunks);

            foreach (var (depotId, depotKey, file) in allFiles)
            {
                ct.ThrowIfCancellationRequested();
                var relPath = file.FileName.Replace('\\', Path.DirectorySeparatorChar);
                var destPath = Path.Combine(AppPaths.GameFiles, relPath);
                Directory.CreateDirectory(Path.GetDirectoryName(destPath)!);

                // Skip already verified files
                if (File.Exists(destPath) && new FileInfo(destPath).Length == (long)file.TotalSize && file.FileHash != null)
                {
                    var existingHash = await ComputeSha1Async(destPath, ct);
                    if (existingHash.SequenceEqual(file.FileHash))
                    {
                        downloadedBytes += (long)file.TotalSize;
                        completedFiles++;
                        progress.Report(new SteamDownloadProgress
                        {
                            DownloadedBytes = downloadedBytes,
                            TotalBytes = totalBytes,
                            CompletedFiles = completedFiles,
                            TotalFiles = allFiles.Count,
                            CurrentFile = file.FileName,
                            StatusMessage = $"Verified {completedFiles}/{allFiles.Count}: {Path.GetFileName(file.FileName)}"
                        });
                        continue;
                    }
                }

                var tmpPath = destPath + ".part";
                await using (var fs = new FileStream(tmpPath, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    fs.SetLength((long)file.TotalSize);
                    var chunkBuffer = new byte[Math.Max(1024 * 1024, file.Chunks.Max(c => (int)c.UncompressedLength))];
                    var fileLock = new object();

                    var chunkTasks = file.Chunks.Select(async chunk =>
                    {
                        await sem.WaitAsync(ct);
                        try
                        {
                            byte[] localBuf = new byte[chunk.UncompressedLength];
                            int written = 0;
                            Exception? lastEx = null;
                            for (int attempt = 0; attempt < 4; attempt++)
                            {
                                try
                                {
                                    var srv = servers[Interlocked.Increment(ref serverIdx) % servers.Count];
                                    written = await cdnClient.DownloadDepotChunkAsync(depotId, chunk, srv, localBuf, depotKey);
                                    lastEx = null;
                                    break;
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
                            progress.Report(new SteamDownloadProgress
                            {
                                DownloadedBytes = dl,
                                TotalBytes = totalBytes,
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

            Report(progress, "Stardew Valley PC files downloaded and verified!");
        }
        finally
        {
            ctsPump.Cancel();
            try { client.Disconnect(); } catch { }
            try { await pumpTask; } catch { }
        }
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
    {
        progress.Report(new SteamDownloadProgress { StatusMessage = message });
    }
}
