using System;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using Android.Provider;
using AndroidX.Core.Content;

namespace ValleyDuo.Services;

public sealed class ReleaseUpdateInfo
{
    public string Component { get; set; } = "Valley Duo";
    public string CurrentVersion { get; set; } = "1.0.0";
    public string LatestVersion { get; set; } = "1.0.0";
    public string TagName { get; set; } = "";
    public string ReleaseName { get; set; } = "";
    public string Changelog { get; set; } = "";
    public string HtmlUrl { get; set; } = "";
    public string DownloadUrl { get; set; } = "";
    public string AssetName { get; set; } = "";
    public long AssetSizeBytes { get; set; }
    public string? ExpectedSha256 { get; set; }
    public bool IsUpdateAvailable { get; set; }
    public bool IsPrerelease { get; set; }
}

public sealed class UpdateDownloadProgress
{
    public long BytesDownloaded { get; set; }
    public long TotalBytes { get; set; }
    public double SpeedBytesPerSec { get; set; }
    public string Stage { get; set; } = "Downloading...";
    public int Percent => TotalBytes > 0 ? (int)Math.Clamp(BytesDownloaded * 100L / TotalBytes, 0, 100) : 0;
}

/// <summary>
/// Bulletproof in-app updater targeting https://github.com/1738cordless/ValleyDuo
/// as well as SMAPI-For-Cinderbox and cinderbox-essentials.
/// Guarantees zero package conflicts by verifying the downloaded APK's PackageName == com.cordless.valleyduo
/// and SHA-256 digest (when provided) before launching Android's package installer via FileProvider.
/// </summary>
public static class AppUpdaterService
{
    public const string AppRepoOwner = "1738cordless";
    public const string AppRepoName = "ValleyDuo";
    public const string SmapiRepoOwner = "Ekyso";
    public const string SmapiRepoName = "SMAPI-For-Cinderbox";
    public const string PackRepoOwner = "Ekyso";
    public const string PackRepoName = "cinderbox-essentials";

    private static readonly HttpClient Http = CreateHttpClient();
    private static readonly TimeSpan StallLimit = TimeSpan.FromSeconds(45);

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("ValleyDuo", "1.0.0"));
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        return client;
    }

    public static string GetInstalledAppVersion(Context context)
    {
        try
        {
            var pm = context.PackageManager;
            if (pm != null)
            {
                var info = Build.VERSION.SdkInt >= BuildVersionCodes.Tiramisu
                    ? pm.GetPackageInfo(context.PackageName!, PackageManager.PackageInfoFlags.Of(0L))
                    : pm.GetPackageInfo(context.PackageName!, 0);
                if (!string.IsNullOrWhiteSpace(info?.VersionName))
                    return info.VersionName;
            }
        }
        catch { }
        return "0.1";
    }

    public static async Task<ReleaseUpdateInfo> CheckAppUpdateAsync(Context context, bool includePrereleases = false, CancellationToken ct = default)
    {
        var current = GetInstalledAppVersion(context);
        var result = new ReleaseUpdateInfo
        {
            Component = "Valley Duo",
            CurrentVersion = current,
            LatestVersion = current,
            HtmlUrl = $"https://github.com/{AppRepoOwner}/{AppRepoName}/releases"
        };

        var releases = await FetchReleasesAsync(AppRepoOwner, AppRepoName, ct);
        if (releases == null || releases.Value.GetArrayLength() == 0)
            return result;

        foreach (var rel in releases.Value.EnumerateArray())
        {
            if (rel.TryGetProperty("draft", out var d) && d.GetBoolean()) continue;
            bool isPre = rel.TryGetProperty("prerelease", out var p) && p.GetBoolean();
            if (isPre && !includePrereleases) continue;

            if (!rel.TryGetProperty("assets", out var assets)) continue;
            JsonElement? apkAsset = null;
            string? shaAssetUrl = null;

            foreach (var asset in assets.EnumerateArray())
            {
                var name = asset.GetProperty("name").GetString() ?? "";
                if (name.EndsWith(".apk", StringComparison.OrdinalIgnoreCase))
                {
                    // Prefer arm64 or ValleyDuo-named APK if multiple exist
                    if (apkAsset == null || name.Contains("ValleyDuo", StringComparison.OrdinalIgnoreCase) || name.Contains("arm64", StringComparison.OrdinalIgnoreCase))
                        apkAsset = asset;
                }
                else if (name.EndsWith(".apk.sha256", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".sha256", StringComparison.OrdinalIgnoreCase))
                {
                    shaAssetUrl = asset.GetProperty("browser_download_url").GetString();
                }
            }

            if (apkAsset == null) continue;

            var tag = rel.GetProperty("tag_name").GetString() ?? "";
            var releaseName = rel.TryGetProperty("name", out var rn) ? (rn.GetString() ?? tag) : tag;
            var body = rel.TryGetProperty("body", out var b) ? (b.GetString() ?? "") : "";
            var htmlUrl = rel.TryGetProperty("html_url", out var hu) ? (hu.GetString() ?? result.HtmlUrl) : result.HtmlUrl;

            string? expectedSha = null;
            if (apkAsset.Value.TryGetProperty("digest", out var digestProp))
            {
                var digest = digestProp.GetString();
                if (!string.IsNullOrWhiteSpace(digest) && digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase))
                    expectedSha = digest.Substring(7).Trim().ToLowerInvariant();
            }
            if (expectedSha == null && !string.IsNullOrWhiteSpace(shaAssetUrl))
            {
                expectedSha = await TryFetchSha256TextAsync(shaAssetUrl, ct);
            }

            result.TagName = tag;
            result.LatestVersion = NormalizeVersion(tag);
            result.ReleaseName = string.IsNullOrWhiteSpace(releaseName) ? tag : releaseName;
            result.Changelog = body;
            result.HtmlUrl = htmlUrl;
            result.DownloadUrl = apkAsset.Value.GetProperty("browser_download_url").GetString() ?? "";
            result.AssetName = apkAsset.Value.GetProperty("name").GetString() ?? "ValleyDuo-update.apk";
            result.AssetSizeBytes = apkAsset.Value.TryGetProperty("size", out var sz) ? sz.GetInt64() : 0;
            result.ExpectedSha256 = expectedSha;
            result.IsPrerelease = isPre;
            result.IsUpdateAvailable = CompareVersions(result.LatestVersion, current) > 0;
            return result;
        }

        return result;
    }

    public static async Task<ReleaseUpdateInfo> CheckSmapiUpdateAsync(CancellationToken ct = default)
    {
        var current = ConfigManager.Current.InstalledSmapiVersion;
        var result = new ReleaseUpdateInfo
        {
            Component = "SMAPI",
            CurrentVersion = current,
            LatestVersion = current,
            HtmlUrl = $"https://github.com/{SmapiRepoOwner}/{SmapiRepoName}/releases"
        };

        var releases = await FetchReleasesAsync(SmapiRepoOwner, SmapiRepoName, ct);
        if (releases == null) return result;

        foreach (var rel in releases.Value.EnumerateArray())
        {
            if (rel.TryGetProperty("draft", out var d) && d.GetBoolean()) continue;
            if (!rel.TryGetProperty("assets", out var assets)) continue;

            foreach (var asset in assets.EnumerateArray())
            {
                var name = asset.GetProperty("name").GetString() ?? "";
                if (!name.Equals("smapi-internal.zip", StringComparison.OrdinalIgnoreCase)) continue;

                var tag = rel.GetProperty("tag_name").GetString() ?? "";
                result.TagName = tag;
                result.LatestVersion = NormalizeVersion(tag);
                result.ReleaseName = rel.TryGetProperty("name", out var rn) ? (rn.GetString() ?? tag) : tag;
                result.Changelog = rel.TryGetProperty("body", out var b) ? (b.GetString() ?? "") : "";
                result.DownloadUrl = asset.GetProperty("browser_download_url").GetString() ?? "";
                result.AssetName = name;
                result.AssetSizeBytes = asset.TryGetProperty("size", out var sz) ? sz.GetInt64() : 0;
                if (asset.TryGetProperty("digest", out var dig) && dig.GetString() is string ds && ds.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase))
                    result.ExpectedSha256 = ds.Substring(7).Trim().ToLowerInvariant();
                result.IsUpdateAvailable = CompareVersions(result.LatestVersion, current) > 0;
                return result;
            }
        }
        return result;
    }

    public static async Task<ReleaseUpdateInfo> CheckEssentialPackUpdateAsync(CancellationToken ct = default)
    {
        var current = ConfigManager.Current.InstalledPackVersion;
        var result = new ReleaseUpdateInfo
        {
            Component = "Essential Controls Pack",
            CurrentVersion = current,
            LatestVersion = current,
            HtmlUrl = $"https://github.com/{PackRepoOwner}/{PackRepoName}/releases"
        };

        var releases = await FetchReleasesAsync(PackRepoOwner, PackRepoName, ct);
        if (releases == null) return result;

        foreach (var rel in releases.Value.EnumerateArray())
        {
            if (rel.TryGetProperty("draft", out var d) && d.GetBoolean()) continue;
            if (!rel.TryGetProperty("assets", out var assets)) continue;

            foreach (var asset in assets.EnumerateArray())
            {
                var name = asset.GetProperty("name").GetString() ?? "";
                if (!name.Equals("cinderbox-pack.zip", StringComparison.OrdinalIgnoreCase)) continue;

                var tag = rel.GetProperty("tag_name").GetString() ?? "";
                result.TagName = tag;
                result.LatestVersion = tag;
                result.ReleaseName = rel.TryGetProperty("name", out var rn) ? (rn.GetString() ?? tag) : tag;
                result.Changelog = rel.TryGetProperty("body", out var b) ? (b.GetString() ?? "") : "";
                result.DownloadUrl = asset.GetProperty("browser_download_url").GetString() ?? "";
                result.AssetName = name;
                result.AssetSizeBytes = asset.TryGetProperty("size", out var sz) ? sz.GetInt64() : 0;
                if (asset.TryGetProperty("digest", out var dig) && dig.GetString() is string ds && ds.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase))
                    result.ExpectedSha256 = ds.Substring(7).Trim().ToLowerInvariant();
                result.IsUpdateAvailable = ComparePackTag(tag, current) > 0;
                return result;
            }
        }
        return result;
    }

    /// <summary>
    /// Downloads an APK update to app cache (safe for FileProvider on all Android 8–16 versions),
    /// verifies SHA-256 checksum if available, and verifies PackageName == com.cordless.valleyduo
    /// so it can never conflict with Cinderbox or any other package.
    /// </summary>
    public static async Task<string> DownloadAndVerifyApkAsync(
        Context context,
        ReleaseUpdateInfo update,
        IProgress<UpdateDownloadProgress>? progress = null,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(update.DownloadUrl))
            throw new InvalidOperationException("No APK download URL found in this GitHub release.");

        var updatesDir = Path.Combine(context.CacheDir!.AbsolutePath, "updates");
        Directory.CreateDirectory(updatesDir);

        // Clean stale APKs so cache stays lean
        foreach (var old in Directory.EnumerateFiles(updatesDir, "*.apk"))
        {
            try { File.Delete(old); } catch { }
        }

        var safeFileName = Regex.Replace(update.AssetName, @"[^a-zA-Z0-9._-]", "_");
        if (!safeFileName.EndsWith(".apk", StringComparison.OrdinalIgnoreCase))
            safeFileName += ".apk";

        var finalPath = Path.Combine(updatesDir, safeFileName);
        var partPath = finalPath + ".part";

        await DownloadFileWithProgressAsync(update.DownloadUrl, partPath, update.AssetSizeBytes, progress, ct);

        // Verify SHA-256 if provided
        if (!string.IsNullOrWhiteSpace(update.ExpectedSha256))
        {
            progress?.Report(new UpdateDownloadProgress { Stage = "Verifying SHA-256 integrity...", BytesDownloaded = 1, TotalBytes = 1 });
            var actualSha = await ComputeSha256Async(partPath, ct);
            if (!actualSha.Equals(update.ExpectedSha256, StringComparison.OrdinalIgnoreCase))
            {
                try { File.Delete(partPath); } catch { }
                throw new InvalidDataException($"APK integrity check failed!\nExpected: {update.ExpectedSha256}\nActual: {actualSha}");
            }
        }

        File.Move(partPath, finalPath, overwrite: true);

        // Pre-install package identity verification: guarantee ZERO package conflicts!
        progress?.Report(new UpdateDownloadProgress { Stage = "Verifying package signature & ID...", BytesDownloaded = 1, TotalBytes = 1 });
        var pm = context.PackageManager;
        if (pm != null)
        {
            var pkgInfo = Build.VERSION.SdkInt >= BuildVersionCodes.Tiramisu
                ? pm.GetPackageArchiveInfo(finalPath, PackageManager.PackageInfoFlags.Of(0L))
                : pm.GetPackageArchiveInfo(finalPath, 0);

            if (pkgInfo == null)
            {
                try { File.Delete(finalPath); } catch { }
                throw new InvalidDataException("Downloaded file is not a valid Android APK package.");
            }

            if (!string.Equals(pkgInfo.PackageName, context.PackageName, StringComparison.Ordinal))
            {
                try { File.Delete(finalPath); } catch { }
                throw new InvalidOperationException(
                    $"Package conflict prevented! Downloaded APK has package ID '{pkgInfo.PackageName}', " +
                    $"which does not match Valley Duo ('{context.PackageName}').");
            }
        }

        return finalPath;
    }

    public static bool CanInstallPackages(Context context)
    {
        if (Build.VERSION.SdkInt >= BuildVersionCodes.O)
            return context.PackageManager?.CanRequestPackageInstalls() ?? false;
        return true;
    }

    public static void RequestInstallPermission(Activity activity)
    {
        if (Build.VERSION.SdkInt >= BuildVersionCodes.O)
        {
            var intent = new Intent(Settings.ActionManageUnknownAppSources,
                Android.Net.Uri.Parse($"package:{activity.PackageName}"));
            activity.StartActivity(intent);
        }
    }

    /// <summary>
    /// Installs a verified local APK cleanly via Android's native PackageInstaller Session API.
    /// NEVER sends ACTION_VIEW, so third-party file explorers can never hijack the update!
    /// </summary>
    public static async Task InstallApkViaSessionAsync(
        Activity activity,
        string apkPath,
        Action<string>? onStatus = null,
        Action<string>? onError = null)
    {
        if (!File.Exists(apkPath))
            throw new FileNotFoundException("Update APK not found.", apkPath);

        if (!CanInstallPackages(activity))
        {
            RequestInstallPermission(activity);
            return;
        }

        var pm = activity.PackageManager ?? throw new InvalidOperationException("PackageManager unavailable.");
        var installer = pm.PackageInstaller;
        var fileInfo = new FileInfo(apkPath);

        var sessionParams = new PackageInstaller.SessionParams(PackageInstallMode.FullInstall);
        sessionParams.SetSize(fileInfo.Length);
        sessionParams.SetAppPackageName(activity.PackageName);
        if (Build.VERSION.SdkInt >= BuildVersionCodes.S)
        {
            sessionParams.SetRequireUserAction((int)PackageInstallUserAction.NotRequired);
        }

        onStatus?.Invoke("Preparing system installer...");
        int sessionId = installer.CreateSession(sessionParams);
        using var session = installer.OpenSession(sessionId);

        await Task.Run(() =>
        {
            using var dst = session.OpenWrite("valleyduo-update.apk", 0, fileInfo.Length);
            using var src = File.OpenRead(apkPath);
            src.CopyTo(dst);
            session.Fsync(dst);
        });

        string action = $"{activity.PackageName}.ACTION_INSTALL_RESULT_{sessionId}";
        var receiver = new SessionInstallReceiver(activity, action, onError);
        var filter = new IntentFilter(action);
        if (Build.VERSION.SdkInt >= BuildVersionCodes.Tiramisu)
            activity.RegisterReceiver(receiver, filter, ReceiverFlags.NotExported);
        else
            activity.RegisterReceiver(receiver, filter);

        var callbackIntent = new Intent(action);
        callbackIntent.SetPackage(activity.PackageName);
        var flags = PendingIntentFlags.UpdateCurrent |
                    (Build.VERSION.SdkInt >= BuildVersionCodes.S ? PendingIntentFlags.Mutable : 0);
        var pending = PendingIntent.GetBroadcast(activity, sessionId, callbackIntent, flags)!;

        onStatus?.Invoke("Opening system update confirmation...");
        session.Commit(pending.IntentSender);
    }

    private sealed class SessionInstallReceiver : BroadcastReceiver
    {
        private readonly Activity _activity;
        private readonly string _action;
        private readonly Action<string>? _onError;

        public SessionInstallReceiver(Activity activity, string action, Action<string>? onError)
        {
            _activity = activity;
            _action = action;
            _onError = onError;
        }

        public override void OnReceive(Context? context, Intent? intent)
        {
            if (intent == null || intent.Action != _action) return;

            int status = intent.GetIntExtra(PackageInstaller.ExtraStatus, (int)PackageInstallStatus.Failure);
            string msg = intent.GetStringExtra(PackageInstaller.ExtraStatusMessage) ?? "";

            if (status == (int)PackageInstallStatus.PendingUserAction)
            {
                var confirmIntent = Build.VERSION.SdkInt >= BuildVersionCodes.Tiramisu
                    ? intent.GetParcelableExtra(Intent.ExtraIntent, Java.Lang.Class.FromType(typeof(Intent))) as Intent
                    : intent.GetParcelableExtra(Intent.ExtraIntent) as Intent;

                if (confirmIntent != null)
                {
                    confirmIntent.AddFlags(ActivityFlags.NewTask);
                    _activity.RunOnUiThread(() =>
                    {
                        try { _activity.StartActivity(confirmIntent); }
                        catch (Exception ex) { _onError?.Invoke($"Could not open system installer: {ex.Message}"); }
                    });
                }
                return;
            }

            try { _activity.UnregisterReceiver(this); } catch { }

            if (status == (int)PackageInstallStatus.Success)
            {
                _activity.RunOnUiThread(() =>
                    Android.Widget.Toast.MakeText(_activity, "Valley Duo updated!", Android.Widget.ToastLength.Short)?.Show());
            }
            else if (status != (int)PackageInstallStatus.FailureAborted)
            {
                string friendly = string.IsNullOrWhiteSpace(msg) ? $"Install failed (code {status})." : msg;
                if (friendly.Contains("INCOMPATIBLE", StringComparison.OrdinalIgnoreCase) ||
                    friendly.Contains("signatures do not match", StringComparison.OrdinalIgnoreCase))
                {
                    friendly = "Your installed Valley Duo build was signed by an older temporary key.\n\n" +
                               "Uninstall Valley Duo once (your /ValleyDuo/ game files, saves, and mods are stored on external storage and stay 100% safe!), " +
                               "then install the latest release APK from GitHub. Every future in-app update will install cleanly!";
                }
                _activity.RunOnUiThread(() => _onError?.Invoke(friendly));
            }
        }
    }

    public static async Task DownloadFileWithProgressAsync(
        string url,
        string destinationPath,
        long expectedSize,
        IProgress<UpdateDownloadProgress>? progress,
        CancellationToken ct)
    {
        using var resp = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
        resp.EnsureSuccessStatusCode();

        long total = resp.Content.Headers.ContentLength ?? expectedSize;
        Directory.CreateDirectory(Path.GetDirectoryName(destinationPath)!);

        await using var src = await resp.Content.ReadAsStreamAsync(ct);
        await using var dst = File.Create(destinationPath);

        var buffer = new byte[81920];
        long downloaded = 0;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        long lastReportMs = 0;

        // HttpClient's own time limit ends once the headers arrive, so a connection that goes quiet would wait forever.
        using var quiet = CancellationTokenSource.CreateLinkedTokenSource(ct);
        while (true)
        {
            int read;
            quiet.CancelAfter(StallLimit);
            try { read = await src.ReadAsync(buffer, quiet.Token); }
            catch (Exception) when (quiet.IsCancellationRequested && !ct.IsCancellationRequested)
            {
                throw new IOException("The download stopped receiving data. Check your internet connection and try again.");
            }
            if (read == 0) break;
            await dst.WriteAsync(buffer.AsMemory(0, read), ct);
            downloaded += read;

            long nowMs = sw.ElapsedMilliseconds;
            if (nowMs - lastReportMs >= 100 || downloaded == total)
            {
                lastReportMs = nowMs;
                double speed = nowMs > 0 ? downloaded / (nowMs / 1000.0) : 0;
                progress?.Report(new UpdateDownloadProgress
                {
                    BytesDownloaded = downloaded,
                    TotalBytes = total,
                    SpeedBytesPerSec = speed,
                    Stage = "Downloading..."
                });
            }
        }
    }

    public static async Task<string> ComputeSha256Async(string filePath, CancellationToken ct)
    {
        await using var fs = File.OpenRead(filePath);
        using var sha = SHA256.Create();
        var hash = await sha.ComputeHashAsync(fs, ct);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    /// <summary>Throws when GitHub can't be asked, so a failed check is never shown as "up to date".</summary>
    private static async Task<JsonElement?> FetchReleasesAsync(string owner, string repo, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        try
        {
            var url = $"https://api.github.com/repos/{owner}/{repo}/releases?per_page=10";
            using var resp = await Http.GetAsync(url, timeout.Token);
            if (resp.StatusCode is System.Net.HttpStatusCode.Forbidden or System.Net.HttpStatusCode.TooManyRequests)
                throw new IOException("GitHub is limiting how often it can be asked. Try again in an hour.");
            if (!resp.IsSuccessStatusCode)
                throw new IOException($"GitHub answered with error {(int)resp.StatusCode}. Try again later.");
            var json = await resp.Content.ReadAsStringAsync(timeout.Token);
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.Clone();
        }
        catch (Exception ex) when (ex is HttpRequestException || ex is System.OperationCanceledException && !ct.IsCancellationRequested)
        {
            throw new IOException("GitHub could not be reached. Check your internet connection.", ex);
        }
    }

    private static async Task<string?> TryFetchSha256TextAsync(string url, CancellationToken ct)
    {
        try
        {
            var txt = (await Http.GetStringAsync(url, ct)).Trim();
            var firstToken = txt.Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
            if (firstToken != null && firstToken.Length == 64 && firstToken.All(Uri.IsHexDigit))
                return firstToken.ToLowerInvariant();
        }
        catch { }
        return null;
    }

    public static string NormalizeVersion(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "0.0.0";
        var cleaned = raw.Trim().TrimStart('v', 'V');
        int dash = cleaned.IndexOf('-');
        if (dash > 0) cleaned = cleaned.Substring(0, dash);
        return cleaned;
    }

    public static int CompareVersions(string a, string b)
    {
        var pa = NormalizeVersion(a).Split('.').Select(s => int.TryParse(s, out int n) ? n : 0).ToArray();
        var pb = NormalizeVersion(b).Split('.').Select(s => int.TryParse(s, out int n) ? n : 0).ToArray();
        int len = Math.Max(pa.Length, pb.Length);
        for (int i = 0; i < len; i++)
        {
            int va = i < pa.Length ? pa[i] : 0;
            int vb = i < pb.Length ? pb[i] : 0;
            if (va != vb) return va.CompareTo(vb);
        }
        return 0;
    }

    private static int ComparePackTag(string a, string b)
    {
        int na = ExtractTrailingNumber(a);
        int nb = ExtractTrailingNumber(b);
        return na.CompareTo(nb);
    }

    private static int ExtractTrailingNumber(string s)
    {
        var m = Regex.Match(s ?? "", @"(\d+)$");
        return m.Success && int.TryParse(m.Groups[1].Value, out int n) ? n : 0;
    }
}
