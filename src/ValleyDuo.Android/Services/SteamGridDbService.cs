using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Android.Graphics;
using Path = System.IO.Path;

namespace ValleyDuo.Services;

public sealed class SteamGridArtworkItem
{
    public int Id { get; set; }
    public string Url { get; set; } = "";
    public string ThumbUrl { get; set; } = "";
    public int Width { get; set; }
    public int Height { get; set; }
    public string Style { get; set; } = "";
    public string Author { get; set; } = "";
    public int Score { get; set; }
}

/// <summary>
/// Built-in SteamGridDB REST API v2 scraper for Stardew Valley (Steam AppID 413150).
/// Connects with the user's free SteamGridDB API token to search, preview, download, and cache
/// Hero Backgrounds and Marquee Logos offline for the Home banner & Launcher dual-screen companion.
/// </summary>
public static class SteamGridDbService
{
    private const uint StardewSteamAppId = 413150;
    private const string ApiBase = "https://www.steamgriddb.com/api/v2";

    private static readonly HttpClient Http = CreateClient();
    private static Bitmap? _cachedHero;
    private static Bitmap? _cachedMarquee;

    private static HttpClient CreateClient()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        c.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("ValleyDuo", "0.4"));
        return c;
    }

    public static bool HasApiKey => !string.IsNullOrWhiteSpace(ConfigManager.Current.SteamGridDbApiKey);
    public static bool HasHeroArtwork => File.Exists(AppPaths.HeroBackgroundFile);
    public static bool HasMarqueeArtwork => File.Exists(AppPaths.MarqueeLogoFile);

    public static Bitmap? LoadHeroBitmap()
    {
        if (_cachedHero != null && !_cachedHero.IsRecycled) return _cachedHero;
        if (!File.Exists(AppPaths.HeroBackgroundFile)) return null;
        try
        {
            _cachedHero = BitmapFactory.DecodeFile(AppPaths.HeroBackgroundFile);
            return _cachedHero;
        }
        catch { return null; }
    }

    public static Bitmap? LoadMarqueeBitmap()
    {
        if (_cachedMarquee != null && !_cachedMarquee.IsRecycled) return _cachedMarquee;
        if (!File.Exists(AppPaths.MarqueeLogoFile)) return null;
        try
        {
            _cachedMarquee = BitmapFactory.DecodeFile(AppPaths.MarqueeLogoFile);
            return _cachedMarquee;
        }
        catch { return null; }
    }

    public static void InvalidateCache()
    {
        // Not recycled: the home screen can still be showing them, and drawing a recycled picture crashes the app.
        _cachedHero = null;
        _cachedMarquee = null;
    }

    public static void ClearArtwork()
    {
        InvalidateCache();
        try { if (File.Exists(AppPaths.HeroBackgroundFile)) File.Delete(AppPaths.HeroBackgroundFile); } catch { }
        try { if (File.Exists(AppPaths.MarqueeLogoFile)) File.Delete(AppPaths.MarqueeLogoFile); } catch { }
    }

    public static async Task<int> ResolveStardewGameIdAsync(string apiKey, CancellationToken ct = default)
    {
        if (ConfigManager.Current.SteamGridDbGameId > 0)
            return ConfigManager.Current.SteamGridDbGameId;

        using var req = new HttpRequestMessage(HttpMethod.Get, $"{ApiBase}/games/steam/{StardewSteamAppId}");
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey.Trim());

        using var resp = await Http.SendAsync(req, ct);
        if (resp.StatusCode == System.Net.HttpStatusCode.Unauthorized)
            throw new UnauthorizedAccessException("Invalid SteamGridDB API token. Please check your token at steamgriddb.com/profile/preferences/api.");
        resp.EnsureSuccessStatusCode();

        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct));
        if (doc.RootElement.TryGetProperty("data", out var data) && data.TryGetProperty("id", out var idProp))
        {
            int id = idProp.GetInt32();
            ConfigManager.Current.SteamGridDbGameId = id;
            ConfigManager.Save();
            return id;
        }
        throw new Exception("Could not resolve Stardew Valley on SteamGridDB.");
    }

    public static Task<List<SteamGridArtworkItem>> FetchHeroesAsync(string apiKey, CancellationToken ct = default)
        => FetchMediaAsync("heroes", apiKey, ct);

    public static Task<List<SteamGridArtworkItem>> FetchMarqueesAsync(string apiKey, CancellationToken ct = default)
        => FetchMediaAsync("logos", apiKey, ct);

    private static async Task<List<SteamGridArtworkItem>> FetchMediaAsync(string kind, string apiKey, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(apiKey))
            throw new InvalidOperationException("Please add your SteamGridDB API token first.");

        int gameId = await ResolveStardewGameIdAsync(apiKey, ct);
        var url = $"{ApiBase}/{kind}/game/{gameId}?nsfw=false&humor=false&epilepsy=false&limit=24";

        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey.Trim());

        using var resp = await Http.SendAsync(req, ct);
        if (resp.StatusCode == System.Net.HttpStatusCode.Unauthorized)
            throw new UnauthorizedAccessException("Invalid SteamGridDB API token.");
        resp.EnsureSuccessStatusCode();

        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct));
        var list = new List<SteamGridArtworkItem>();
        if (doc.RootElement.TryGetProperty("data", out var arr) && arr.ValueKind == JsonValueKind.Array)
        {
            foreach (var el in arr.EnumerateArray())
            {
                var itemUrl = el.TryGetProperty("url", out var u) ? (u.GetString() ?? "") : "";
                if (string.IsNullOrWhiteSpace(itemUrl)) continue;
                var thumb = el.TryGetProperty("thumb", out var t) ? (t.GetString() ?? itemUrl) : itemUrl;
                var author = "";
                if (el.TryGetProperty("author", out var au) && au.ValueKind == JsonValueKind.Object && au.TryGetProperty("name", out var an))
                    author = an.GetString() ?? "";

                list.Add(new SteamGridArtworkItem
                {
                    Id = el.TryGetProperty("id", out var idp) ? idp.GetInt32() : 0,
                    Url = itemUrl,
                    ThumbUrl = thumb,
                    Width = el.TryGetProperty("width", out var wp) ? wp.GetInt32() : 0,
                    Height = el.TryGetProperty("height", out var hp) ? hp.GetInt32() : 0,
                    Style = el.TryGetProperty("style", out var sp) ? (sp.GetString() ?? "") : "",
                    Author = author,
                    Score = el.TryGetProperty("score", out var sc) ? sc.GetInt32() : 0
                });
            }
        }
        return list.OrderByDescending(i => i.Score).ToList();
    }

    public static async Task<Bitmap?> DownloadThumbnailAsync(string url, CancellationToken ct = default)
    {
        try
        {
            var bytes = await Http.GetByteArrayAsync(url, ct);
            var opts = new BitmapFactory.Options { InSampleSize = 1 };
            return BitmapFactory.DecodeByteArray(bytes, 0, bytes.Length, opts);
        }
        catch { return null; }
    }

    public static async Task SaveHeroFromUrlAsync(string url, CancellationToken ct = default)
    {
        AppPaths.EnsureDirectories();
        var bytes = await Http.GetByteArrayAsync(url, ct);
        var tmp = AppPaths.HeroBackgroundFile + ".tmp";
        await File.WriteAllBytesAsync(tmp, bytes, ct);
        File.Move(tmp, AppPaths.HeroBackgroundFile, overwrite: true);
        InvalidateCache();
    }

    public static async Task SaveMarqueeFromUrlAsync(string url, CancellationToken ct = default)
    {
        AppPaths.EnsureDirectories();
        var bytes = await Http.GetByteArrayAsync(url, ct);
        var tmp = AppPaths.MarqueeLogoFile + ".tmp";
        await File.WriteAllBytesAsync(tmp, bytes, ct);
        File.Move(tmp, AppPaths.MarqueeLogoFile, overwrite: true);
        InvalidateCache();
    }

    public static async Task AutoScrapeBestAsync(string apiKey, CancellationToken ct = default)
    {
        var heroes = await FetchHeroesAsync(apiKey, ct);
        var logos = await FetchMarqueesAsync(apiKey, ct);

        if (heroes.Count > 0)
            await SaveHeroFromUrlAsync(heroes[0].Url, ct);
        if (logos.Count > 0)
            await SaveMarqueeFromUrlAsync(logos[0].Url, ct);
    }
}
