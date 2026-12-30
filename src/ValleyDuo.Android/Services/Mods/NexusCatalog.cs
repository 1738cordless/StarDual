using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace ValleyDuo.Services.Mods;

public enum CatalogSort { Downloads, Endorsements, Updated, Newest, Name }

public sealed record CatalogQuery(string Search = "", string Category = "", CatalogSort Sort = CatalogSort.Downloads, bool IncludeOlder = false);

/// <param name="Received">How many mods Nexus sent, before known-broken ones were taken out. The next page starts after these.</param>
public sealed record CatalogPage(List<NexusModSummary> Mods, int Received, int Total);

public sealed class NexusModDetails
{
    public NexusModSummary Summary { get; set; } = new();
    public List<string> Images { get; } = new();
    /// <summary>The small version of each picture, for the ones that have one.</summary>
    public Dictionary<string, string> Thumbnails { get; } = new();
    public string Description { get; set; } = "";
    public List<NexusRequirement> Requirements { get; } = new();
}

public sealed record NexusRequirement(int? ModId, string Name, string Notes, string Url);

public sealed record NxmLink(int ModId, int FileId, string Key, string Expires);

/// <summary>
/// The Nexus Mods catalogue. Browsing works without an account. Lists come from the GraphQL API because
/// it can page through everything, and pictures and the full description come from the v3 API.
/// </summary>
public static class NexusCatalog
{
    public const string Domain = "stardewvalley";
    public const int PageSize = 40;
    /// <summary>SMAPI is built into Valley Duo, and the PC download of it would do nothing here.</summary>
    private const int SmapiModId = 2400;

    /// <summary>Stardew Valley 1.6 changed how most mods work, so older uploads are hidden unless asked for.</summary>
    public static readonly DateTimeOffset Game16Release = new(2024, 3, 19, 0, 0, 0, TimeSpan.Zero);

    /// <summary>The kinds of mod Nexus sorts Stardew Valley mods into, most useful first.</summary>
    public static readonly string[] Categories =
    {
        "Gameplay Mechanics", "Expansions", "Visuals and Graphics", "User Interface", "Portraits", "Characters", "New Characters",
        "Maps", "Locations", "Buildings", "Interiors", "Furniture", "Items", "Crafting", "Crops", "Fishing", "Livestock and Animals",
        "Pets / Horses", "Clothing", "Player", "Dialogue", "Events", "Audio", "Cheats", "Modding Tools", "Miscellaneous"
    };

    private const string ModFields = """
        modId name summary author version pictureUrl thumbnailUrl downloads endorsements createdAt updatedAt
        modCategory { name }
        modRequirements { nexusRequirements { nodes { modId modName notes url externalRequirement } } }
        """;

    private static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        c.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("ValleyDuo", "1.0.0"));
        return c;
    }

    // ==================== Lists ====================

    public static async Task<CatalogPage> FetchPageAsync(CatalogQuery query, int offset, CancellationToken ct = default)
    {
        using var doc = await PostAsync(
            $$"""
            query Mods($filter: ModsFilter, $sort: [ModsSort!], $offset: Int, $count: Int) {
              mods(filter: $filter, sort: $sort, offset: $offset, count: $count) { totalCount nodes { {{ModFields}} } }
            }
            """,
            new { filter = BuildFilter(query), sort = BuildSort(query.Sort), offset, count = PageSize }, ct);
        return ParsePage(doc.RootElement);
    }

    public static Dictionary<string, object> BuildFilter(CatalogQuery query)
    {
        static object[] Is(string value, string op = "EQUALS") => new object[] { new { value, op } };

        var filter = new Dictionary<string, object>
        {
            ["gameDomainName"] = Is(Domain),
            ["adultContent"] = new object[] { new { value = false, op = "EQUALS" } }
        };
        var words = query.Search.Trim();
        if (words.Length > 0) filter["name"] = Is(words, "WILDCARD"); // Matches anywhere in the name. Adding * finds nothing.
        if (query.Category.Length > 0)
        {
            // Nexus matches part of the name too, so "Characters" would include every "New Characters" mod.
            var overlap = Categories.Where(c => c != query.Category && c.Contains(query.Category)).Select(c => Is(c, "NOT_EQUALS")[0]);
            filter["categoryName"] = Is(query.Category).Concat(overlap).ToArray();
        }
        if (!query.IncludeOlder) filter["updatedAt"] = Is(Game16Release.ToUnixTimeSeconds().ToString(), "GTE");
        return filter;
    }

    private static object[] BuildSort(CatalogSort sort)
    {
        var (field, direction) = sort switch
        {
            CatalogSort.Endorsements => ("endorsements", "DESC"),
            CatalogSort.Updated => ("updatedAt", "DESC"),
            CatalogSort.Newest => ("createdAt", "DESC"),
            CatalogSort.Name => ("name", "ASC"),
            _ => ("downloads", "DESC")
        };
        return new object[] { new Dictionary<string, object> { [field] = new { direction } } };
    }

    /// <summary>Looks up mods by their Nexus number, for the pictures and download counts of installed mods.</summary>
    public static async Task<List<NexusModSummary>> FetchByIdsAsync(IEnumerable<int> modIds, CancellationToken ct = default)
    {
        var found = new List<NexusModSummary>();
        foreach (var batch in modIds.Distinct().Chunk(50))
        {
            using var doc = await PostAsync(
                $$"""
                query ById($ids: [CompositeDomainWithIdInput!]!) { legacyModsByDomain(ids: $ids) { nodes { {{ModFields}} } } }
                """,
                new { ids = batch.Select(id => new { gameDomain = Domain, modId = id }) }, ct);
            if (Path(doc.RootElement, "data", "legacyModsByDomain", "nodes") is { ValueKind: JsonValueKind.Array } nodes)
                found.AddRange(nodes.EnumerateArray().Select(ParseMod).OfType<NexusModSummary>());
        }
        return found;
    }

    private static async Task<JsonDocument> PostAsync(string query, object variables, CancellationToken ct)
    {
        using var body = new StringContent(JsonSerializer.Serialize(new { query, variables }), Encoding.UTF8, "application/json");
        using var resp = await Http.PostAsync("https://api.nexusmods.com/v2/graphql", body, ct);
        if ((int)resp.StatusCode == 429) throw new HttpRequestException("Nexus Mods is busy. Wait a minute and try again.");
        resp.EnsureSuccessStatusCode();
        var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct));
        if (doc.RootElement.TryGetProperty("errors", out var errors) && errors.ValueKind == JsonValueKind.Array && errors.GetArrayLength() > 0)
        {
            var message = Text(errors[0], "message");
            doc.Dispose();
            throw new HttpRequestException($"Nexus Mods refused the request: {message}");
        }
        return doc;
    }

    public static CatalogPage ParsePage(JsonElement root)
    {
        if (Path(root, "data", "mods") is not { } mods || Path(mods, "nodes") is not { ValueKind: JsonValueKind.Array } nodes)
            return new CatalogPage(new(), 0, 0);
        return new CatalogPage(
            nodes.EnumerateArray().Select(ParseMod).OfType<NexusModSummary>().ToList(),
            nodes.GetArrayLength(),
            (int)Number(mods, "totalCount"));
    }

    private static NexusModSummary? ParseMod(JsonElement el)
    {
        int id = (int)Number(el, "modId");
        if (id is 0 or SmapiModId) return null;
        var mod = new NexusModSummary
        {
            ModId = id,
            Name = Text(el, "name"),
            Summary = System.Net.WebUtility.HtmlDecode(Text(el, "summary")),
            Author = Text(el, "author"),
            Version = Text(el, "version"),
            PictureUrl = Text(el, "pictureUrl"),
            ThumbnailUrl = Text(el, "thumbnailUrl"),
            Category = Path(el, "modCategory", "name")?.GetString() ?? "",
            Endorsements = Number(el, "endorsements"),
            Downloads = Number(el, "downloads"),
            UpdatedAt = DateTimeOffset.TryParse(Text(el, "updatedAt"), out var updated) ? updated : null
        };
        if (Path(el, "modRequirements", "nexusRequirements", "nodes") is { ValueKind: JsonValueKind.Array } reqs)
            foreach (var r in reqs.EnumerateArray())
            {
                bool external = Path(r, "externalRequirement") is { ValueKind: JsonValueKind.True };
                int reqId = (int)Number(r, "modId");
                mod.Requirements.Add(new NexusRequirement(external || reqId == 0 ? null : reqId, Text(r, "modName"), Text(r, "notes"), Text(r, "url")));
            }
        // SMAPI itself is built in, so it's never something the player has to add.
        mod.Requirements.RemoveAll(r => r.ModId == SmapiModId || r.Name.StartsWith("SMAPI", StringComparison.OrdinalIgnoreCase));
        return mod;
    }

    // ==================== One mod ====================

    public static async Task<NexusModDetails> FetchDetailsAsync(int modId, CancellationToken ct = default)
    {
        var summaryTask = FetchByIdsAsync(new[] { modId }, ct);
        using var resp = await Http.GetAsync($"https://api.nexusmods.com/v3/games/{Domain}/mods/{modId}", ct);
        resp.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct));
        var details = ParseDetails(doc.RootElement);
        details.Summary = (await summaryTask).FirstOrDefault() ?? details.Summary;
        details.Requirements.AddRange(details.Summary.Requirements);
        return details;
    }

    public static NexusModDetails ParseDetails(JsonElement root)
    {
        var data = Path(root, "data") ?? root;
        var details = new NexusModDetails { Description = Text(data, "description") };
        void Add(JsonElement image)
        {
            var url = Text(image, "url");
            if (url.Length == 0 || details.Images.Contains(url)) return;
            details.Images.Add(url);
            if (Text(image, "thumbnail_url") is { Length: > 0 } small) details.Thumbnails[url] = small;
        }
        if (Path(data, "primary_image") is { ValueKind: JsonValueKind.Object } primary) Add(primary);
        if (Path(data, "gallery_images") is { ValueKind: JsonValueKind.Array } gallery)
            foreach (var image in gallery.EnumerateArray()) Add(image);

        details.Summary = new NexusModSummary
        {
            ModId = int.TryParse(Text(data, "game_scoped_id"), out var id) ? id : 0,
            Name = Text(data, "name"),
            Author = Text(data, "author"),
            Version = Text(data, "version"),
            Category = Path(data, "category", "name")?.GetString() ?? "",
            PictureUrl = details.Images.FirstOrDefault() ?? "",
            Downloads = Path(data, "stats") is { } stats ? Number(stats, "downloads") : 0,
            Endorsements = Path(data, "stats") is { } s ? Number(s, "endorsements") : 0
        };
        return details;
    }

    /// <summary>Reads the nxm:// link that the "Mod manager download" button on the Nexus website opens.</summary>
    public static NxmLink? ParseNxmLink(string? link)
    {
        var m = Regex.Match(link ?? "", @"^nxm://stardewvalley/mods/(\d+)/files/(\d+)(?:\?(.*))?$", RegexOptions.IgnoreCase);
        if (!m.Success) return null;
        string Arg(string name) => Regex.Match(m.Groups[3].Value, $@"(?:^|&){name}=([^&]*)").Groups[1].Value;
        return int.TryParse(m.Groups[1].Value, out var mod) && int.TryParse(m.Groups[2].Value, out var file)
            ? new NxmLink(mod, file, Uri.UnescapeDataString(Arg("key")), Arg("expires"))
            : null;
    }

    // ==================== What won't work ====================

    /// <summary>Mods that Android players report as not working. Source: the "How to mod on Android" thread on the Stardew Valley forums.</summary>
    private static readonly string[] ReportedOnAndroid = { "Clear Glasses", "Wizardry", "Walk of Life" };

    public static ModProblem? FindKnownProblem(NexusModSummary mod, IReadOnlyList<KnownModStatus> known)
    {
        foreach (var k in known)
        {
            if (k.NexusModId != mod.ModId && !k.Name.Equals(mod.Name.Trim(), StringComparison.OrdinalIgnoreCase)) continue;
            if (mod.Version.Length == 0 || !k.AppliesTo(mod.Version)) continue;
            var reason = string.IsNullOrWhiteSpace(k.Reason) ? "" : $" The reason given: {k.Reason!.TrimEnd('.')}.";
            if (k.Status == "AssumeBroken")
                return new ModProblem("Doesn't work with this version of the game", $"SMAPI blocks version {mod.Version} because it's known to be broken.{reason}");
            if (k.Status == "Obsolete")
                return new ModProblem("No longer needed", $"SMAPI won't load this mod.{reason}");
        }
        return ReportedProblem(mod.Name);
    }

    public static ModProblem? ReportedProblem(string name)
    {
        if (ReportedOnAndroid.Any(n => name.Trim().Equals(n, StringComparison.OrdinalIgnoreCase)))
            return new ModProblem("Reported not to work on Android", "Players on the Stardew Valley forums say this mod doesn't work in Android launchers like this one.");
        return name.Contains("ReShade", StringComparison.OrdinalIgnoreCase)
            ? new ModProblem("ReShade only works on PC", "ReShade is a separate Windows program that changes the picture. It can't run on Android.")
            : null;
    }

    // ==================== JSON helpers ====================

    private static JsonElement? Path(JsonElement el, params string[] names)
    {
        foreach (var name in names)
            if (el.ValueKind != JsonValueKind.Object || !el.TryGetProperty(name, out el)) return null;
        return el.ValueKind == JsonValueKind.Null ? null : el;
    }

    private static string Text(JsonElement el, string name)
        => Path(el, name) is { ValueKind: JsonValueKind.String or JsonValueKind.Number } v ? v.ToString() : "";

    private static long Number(JsonElement el, string name)
        => Path(el, name) is not { } v ? 0
            : v.ValueKind == JsonValueKind.Number ? (v.TryGetInt64(out var n) ? n : 0)
            : v.ValueKind == JsonValueKind.String && long.TryParse(v.GetString(), out n) ? n : 0;
}
