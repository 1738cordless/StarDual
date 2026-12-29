using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ValleyDuo.Services.Mods;

public enum RequirementState { Installed, Missing, TurnedOff, TooOld }

public sealed record ModRequirement(string UniqueId, string Name, string? MinimumVersion, RequirementState State, string? InstalledVersion = null, int? NexusModId = null)
{
    public bool IsMet => State == RequirementState.Installed;
}

/// <summary>A reason why a mod won't work with this setup, in words for the player.</summary>
public sealed record ModProblem(string Title, string Detail);

/// <summary>One entry from SMAPI's own list of mods that are known to be broken or no longer needed.</summary>
public sealed record KnownModStatus(string Name, string UniqueId, int? NexusModId, string Status, string? UpToVersion, string? FromVersion, string? Reason, bool IgnoreDependencies)
{
    public bool AppliesTo(string version)
        => (UpToVersion == null || ModVersion.Compare(version, UpToVersion) <= 0)
        && (FromVersion == null || ModVersion.Compare(version, FromVersion) >= 0);
}

/// <summary>
/// Works out which installed mods can't run, and why. It only uses facts that can be checked on the device:
/// manifests, SMAPI's bundled compatibility data, SMAPI's last log, and content packs that replace the same game file.
/// </summary>
public static class ModCompatibility
{
    private static readonly JsonDocumentOptions Lenient = new() { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip };
    private static readonly Regex SkippedLine = new(@"^(?:\[[^\]]+\])?\s*-\s+(?<name>.+?)\s+(?<ver>\d[\w.\-+]*)\s+because\s+(?<why>.+)$", RegexOptions.Compiled);

    // ==================== Sources ====================

    public static List<KnownModStatus> LoadKnownStatuses(string metadataPath)
    {
        var result = new List<KnownModStatus>();
        if (!File.Exists(metadataPath)) return result;
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(metadataPath), Lenient);
            if (!doc.RootElement.TryGetProperty("ModData", out var data)) return result;
            foreach (var mod in data.EnumerateObject())
            {
                var fields = mod.Value.EnumerateObject().ToList();
                string? Text(string key) => fields.FirstOrDefault(f => f.Name == key).Value is { ValueKind: JsonValueKind.String } v ? v.GetString() : null;

                var id = Text("Id");
                if (string.IsNullOrWhiteSpace(id)) continue;
                var nexus = Regex.Match(Text("Default | UpdateKey") ?? "", @"Nexus:(\d+)", RegexOptions.IgnoreCase);
                bool ignoreDeps = fields.Any(f => f.Name == "IgnoreDependencies" && f.Value.ValueKind == JsonValueKind.True);

                foreach (var f in fields.Where(f => f.Name.EndsWith("| Status", StringComparison.Ordinal)))
                {
                    var status = f.Value.GetString() ?? "";
                    var range = f.Name[..f.Name.IndexOf('|')].Trim();
                    var bounds = range.Split('~');
                    string? from = bounds.Length > 1 && bounds[0].Length > 0 ? bounds[0] : null;
                    string? to = bounds.Length > 1 ? (bounds[1].Length > 0 ? bounds[1] : null) : range;
                    result.Add(new KnownModStatus(
                        mod.Name, id, nexus.Success ? int.Parse(nexus.Groups[1].Value) : null, status, to, from,
                        Text($"{range} | StatusReasonPhrase") ?? Text($"{range} | StatusReasonDetails"), ignoreDeps));
                }
            }
        }
        catch { }
        return result;
    }

    /// <summary>Reads the "Skipped mods" list from the last SMAPI log: mod name and version, with SMAPI's reason.</summary>
    public static Dictionary<(string Name, string Version), string> ReadSkippedMods(IEnumerable<string> logLines)
    {
        var result = new Dictionary<(string, string), string>();
        bool inside = false;
        foreach (var line in logLines)
        {
            if (line.EndsWith("Skipped mods", StringComparison.OrdinalIgnoreCase)) { inside = true; continue; }
            if (!inside) continue;
            // The next section heading ("Broken mods", "Loaded 12 mods") ends the list.
            if (Regex.IsMatch(line, @"^\[[^\]]+\]\s+(Loaded|Patched|Changed|Broken|Found)\b")) break;
            var m = SkippedLine.Match(line);
            if (m.Success) result[(m.Groups["name"].Value.Trim().ToLowerInvariant(), m.Groups["ver"].Value)] = m.Groups["why"].Value.Trim();
        }
        return result;
    }

    /// <summary>
    /// The game files a content pack replaces outright. Content Patcher drops both replacements when two packs
    /// claim the same file, so those pairs are real conflicts. Anything conditional is left out.
    /// </summary>
    public static HashSet<string> ReadReplacedAssets(string contentPackFolder)
    {
        var assets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void Read(string path, int depth)
        {
            if (depth > 4 || !seen.Add(path)) return;
            try
            {
                var file = new FileInfo(path);
                if (!file.Exists || file.Length > 4_000_000) return;
                using var doc = JsonDocument.Parse(File.ReadAllText(path), Lenient);
                if (Get(doc.RootElement, "Changes") is not { ValueKind: JsonValueKind.Array } changes) return;
                foreach (var change in changes.EnumerateArray())
                {
                    if (Get(change, "When") is { ValueKind: JsonValueKind.Object } when && when.EnumerateObject().Any()) continue;
                    if (Get(change, "Enabled") is { } enabled && !string.Equals(enabled.ToString(), "true", StringComparison.OrdinalIgnoreCase)) continue;
                    var action = Get(change, "Action")?.ToString() ?? "";

                    if (action.Equals("Include", StringComparison.OrdinalIgnoreCase))
                    {
                        foreach (var part in Literals(Get(change, "FromFile")))
                            Read(Path.Combine(contentPackFolder, part.Replace('\\', '/')), depth + 1);
                    }
                    else if (action.Equals("Load", StringComparison.OrdinalIgnoreCase))
                    {
                        var priority = Get(change, "Priority")?.ToString();
                        if (!string.IsNullOrWhiteSpace(priority) && !priority.Equals("Exclusive", StringComparison.OrdinalIgnoreCase)) continue;
                        if (Get(change, "TargetLocale") is { ValueKind: JsonValueKind.String }) continue;
                        foreach (var target in Literals(Get(change, "Target")))
                            assets.Add(Regex.Replace(target, @"[\\/]+", "/"));
                    }
                }
            }
            catch { }
        }

        Read(Path.Combine(contentPackFolder, "content.json"), 0);
        return assets;
    }

    private static IEnumerable<string> Literals(JsonElement? value)
        => value is not { ValueKind: JsonValueKind.String } v ? []
            : v.GetString()!.Split(',').Select(p => p.Trim()).Where(p => p.Length > 0 && !p.Contains("{{"));

    private static JsonElement? Get(JsonElement obj, string name)
    {
        if (obj.ValueKind != JsonValueKind.Object) return null;
        foreach (var p in obj.EnumerateObject())
            if (p.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) return p.Value;
        return null;
    }

    public static string AssemblyVersion(string path, string fallback)
    {
        try { return AssemblyName.GetAssemblyName(path).Version?.ToString() ?? fallback; }
        catch { return fallback; }
    }

    // ==================== Analysis ====================

    public static void Analyse(
        IReadOnlyList<InstalledModInfo> mods,
        IReadOnlyList<KnownModStatus> known,
        IReadOnlyDictionary<(string Name, string Version), string> skipped,
        Func<InstalledModInfo, HashSet<string>> replacedAssets,
        string smapiVersion,
        string gameVersion)
    {
        var byId = mods.Where(m => m.UniqueId.Length > 0)
            .GroupBy(m => m.UniqueId, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);
        var knownById = known.ToLookup(k => k.UniqueId, StringComparer.OrdinalIgnoreCase);

        foreach (var mod in mods)
        {
            mod.Problems.Clear();
            mod.Requirements.Clear();
            mod.MissingDependencies.Clear();

            foreach (var dep in mod.Dependencies.Where(d => d.Required))
            {
                var copies = byId.GetValueOrDefault(dep.UniqueId);
                var found = copies?.FirstOrDefault(c => c.IsEnabled) ?? copies?.FirstOrDefault();
                var state = found == null ? RequirementState.Missing
                    : !found.IsEnabled ? RequirementState.TurnedOff
                    : !string.IsNullOrWhiteSpace(dep.MinimumVersion) && ModVersion.Compare(found.Version, dep.MinimumVersion) < 0 ? RequirementState.TooOld
                    : RequirementState.Installed;
                mod.Requirements.Add(new ModRequirement(
                    dep.UniqueId, found?.Name ?? FriendlyName(dep.UniqueId, knownById), dep.MinimumVersion, state,
                    found?.Version, found?.NexusModId ?? knownById[dep.UniqueId].FirstOrDefault()?.NexusModId));
                if (state != RequirementState.Installed) mod.MissingDependencies.Add(dep.UniqueId);
            }

            var status = knownById[mod.UniqueId].LastOrDefault(k => k.AppliesTo(mod.Version));
            if (status?.IgnoreDependencies == true) mod.MissingDependencies.Clear();
            if (status?.Status == "AssumeBroken")
                mod.Problems.Add(new ModProblem(
                    "Doesn't work with this version of the game",
                    $"SMAPI blocks version {mod.Version} of this mod because it's known to be broken{Because(status.Reason)}. "
                    + (status.UpToVersion == null ? "There's no fixed version that SMAPI knows of." : $"Look for a version newer than {status.UpToVersion}.")));
            else if (status?.Status == "Obsolete")
                mod.Problems.Add(new ModProblem("No longer needed", $"SMAPI won't load this mod: {Sentence(status.Reason ?? "it's no longer maintained")}"));
            else if (NexusCatalog.ReportedProblem(mod.Name) is { } reported)
                mod.Problems.Add(reported);

            if (!string.IsNullOrWhiteSpace(mod.MinimumApiVersion) && ModVersion.Compare(smapiVersion, mod.MinimumApiVersion) < 0)
                mod.Problems.Add(new ModProblem("Needs a newer SMAPI", $"This mod needs SMAPI {mod.MinimumApiVersion}, and Valley Duo runs SMAPI {smapiVersion}. An older version of the mod may work."));
            if (!string.IsNullOrWhiteSpace(mod.MinimumGameVersion) && ModVersion.Compare(gameVersion, mod.MinimumGameVersion) < 0)
                mod.Problems.Add(new ModProblem("Needs a newer Stardew Valley", $"This mod needs Stardew Valley {mod.MinimumGameVersion}, and you have {gameVersion}."));
            if (mod.EntryDllMissing)
                mod.Problems.Add(new ModProblem("Files are missing", "The mod's main file isn't in its folder. Remove the mod and install it again."));

            if (mod.IsEnabled && byId.TryGetValue(mod.UniqueId, out var same) && same.Count(c => c.IsEnabled) > 1)
            {
                var others = same.Where(c => c.IsEnabled && c != mod).Select(c => $"'{c.FolderName}'");
                mod.Problems.Add(new ModProblem("Installed twice", $"There's another copy in {string.Join(" and ", others)}. SMAPI loads neither copy, so remove one."));
            }

            if (mod.IsEnabled && mod.Problems.Count == 0 && mod.MissingDependencies.Count == 0
                && skipped.TryGetValue((mod.Name.ToLowerInvariant(), mod.Version), out var why)
                && !Regex.IsMatch(why, @"\b(requires?|needs?) (other )?mods?\b", RegexOptions.IgnoreCase))
                mod.Problems.Add(new ModProblem("SMAPI couldn't load it", $"The last time you played, SMAPI skipped this mod because {Sentence(why)}"));
        }

        // A mod that needs a broken mod is broken too. Repeat so that it carries through a chain of mods.
        for (bool changed = true; changed;)
        {
            changed = false;
            foreach (var mod in mods.Where(m => m.Problems.Count == 0))
            {
                var broken = mod.Requirements.FirstOrDefault(r => r.State is RequirementState.Installed or RequirementState.TooOld
                    && byId.TryGetValue(r.UniqueId, out var c) && c.Where(x => x.IsEnabled).All(x => x.Problems.Count > 0));
                if (broken == null) continue;
                mod.Problems.Add(new ModProblem($"Needs {broken.Name}, which won't load", $"This mod can't run without {broken.Name}. Fix that mod first and this one should work again."));
                changed = true;
            }
        }

        var packs = mods.Where(m => m.IsEnabled && string.Equals(m.ContentPackFor, "Pathoschild.ContentPatcher", StringComparison.OrdinalIgnoreCase))
            .GroupBy(m => m.UniqueId, StringComparer.OrdinalIgnoreCase).Select(g => g.First());
        var owners = new Dictionary<string, List<InstalledModInfo>>(StringComparer.OrdinalIgnoreCase);
        foreach (var pack in packs)
            foreach (var asset in replacedAssets(pack))
                (owners.TryGetValue(asset, out var list) ? list : owners[asset] = new()).Add(pack);

        foreach (var clash in owners.Where(o => o.Value.Count > 1)
            .SelectMany(o => o.Value.SelectMany(a => o.Value.Where(b => b != a).Select(b => (Mod: a, Other: b, Asset: o.Key))))
            .GroupBy(x => (x.Mod, x.Other)))
        {
            var files = clash.Select(x => x.Asset).ToList();
            var shown = string.Join(", ", files.Take(3)) + (files.Count > 3 ? $" and {files.Count - 3} more" : "");
            clash.Key.Mod.Problems.Add(new ModProblem(
                $"Conflicts with {clash.Key.Other.Name}",
                $"Both mods replace the same game file{(files.Count == 1 ? "" : "s")} ({shown}). When that happens neither replacement is used. Turn one of the two mods off."));
        }
    }

    private static string FriendlyName(string uniqueId, ILookup<string, KnownModStatus> known)
        => known[uniqueId].FirstOrDefault()?.Name ?? SplitWords(uniqueId[(uniqueId.LastIndexOf('.') + 1)..]);

    private static string SplitWords(string s) => Regex.Replace(s, @"(?<=[a-z])(?=[A-Z])", " ");
    private static string Because(string? reason) => string.IsNullOrWhiteSpace(reason) ? "" : $" ({reason!.Trim().TrimEnd('.')})";
    private static string Sentence(string s) => s.TrimEnd().EndsWith('.') ? s.TrimEnd() : s.TrimEnd() + ".";
}
