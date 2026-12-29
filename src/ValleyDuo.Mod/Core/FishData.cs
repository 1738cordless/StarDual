using System;
using System.Collections.Generic;
using System.Linq;
using StardewValley;
using StardewValley.GameData.Locations;

namespace ValleyDuo;

/// <summary>What can be caught at a spot this season, read from the same data the game rolls its catches from, so fish
/// and places added by other mods are here too.</summary>
public sealed class FishData
{
    public sealed class Fish { public string Id; public Item Icon; public string When; public bool Now, Caught, Wanted; }

    public readonly List<Fish> All = new();
    string key;

    /// <summary>Places to choose from: where you are, if there's fishing, then the valley's usual spots.</summary>
    public static List<string> Spots()
    {
        var spots = new List<string>();
        if (Game1.currentLocation is GameLocation here && Entries(here.Name).Any()) spots.Add(here.Name);
        foreach (string name in new[] { "Beach", "Town", "Mountain", "Forest" })
            if (!spots.Contains(name) && Game1.getLocationFromName(name) != null) spots.Add(name);
        return spots;
    }

    public void Forget() { key = null; All.Clear(); }

    /// <summary>Looks again when the clock, the weather or your skill changed.</summary>
    public void Refresh(string spot)
    {
        var loc = Game1.getLocationFromName(spot) ?? Game1.currentLocation;
        string now = $"{spot} {Game1.timeOfDay} {Game1.dayOfMonth} {Game1.seasonIndex} {loc?.IsRainingHere()} {Game1.player.FishingLevel} {Game1.player.fishCaught.Count()}";
        if (now == key || loc == null) return;
        key = now;
        All.Clear();
        var data = DataLoader.Fish(Game1.content);
        Add(spot, loc, data, 0, false);
        var sorted = All.OrderByDescending(f => f.Now).ThenBy(f => f.Caught).ThenBy(f => f.Icon.DisplayName).ToList();
        All.Clear();
        All.AddRange(sorted);
    }

    static IEnumerable<SpawnFishData> Entries(string name)
    {
        var loc = Game1.getLocationFromName(name);
        var data = loc != null ? loc.GetData() : GameLocation.GetData(name);
        return data?.Fish ?? Enumerable.Empty<SpawnFishData>();
    }

    // Chance and anything random isn't a reason to leave a fish off the list.
    static readonly HashSet<string> Rolls = new(StringComparer.OrdinalIgnoreCase) { "RANDOM", "SYNCED_RANDOM", "SYNCED_CHOICE", "SYNCED_SUMMER_RAIN_RANDOM" };

    void Add(string spot, GameLocation loc, Dictionary<string, string> data, int depth, bool inherited)
    {
        foreach (var spawn in Entries(spot))
        {
            if (inherited && !spawn.CanBeInherited || spawn.RequireMagicBait || spawn.Season.HasValue && spawn.Season != Game1.GetSeasonForLocation(loc)) continue;
            if (spawn.Condition != null && !GameStateQuery.CheckConditions(spawn.Condition, loc, Game1.player, ignoreQueryKeys: Rolls)) continue;
            foreach (string id in spawn.RandomItemId is { Count: > 0 } many ? many : new List<string> { spawn.ItemId })
            {
                if (string.IsNullOrWhiteSpace(id)) continue;
                var words = ArgUtility.SplitBySpace(id);
                if (words[0] == "LOCATION_FISH") { if (depth < 2 && words.Length > 1) Add(words[1], loc, data, depth + 1, true); continue; }
                if (words.Length > 1 || ItemRegistry.GetData(id) is not { } item || item.ObjectType != "Fish" && item.Category != StardewValley.Object.FishCategory) continue;
                bool caught = Game1.player.fishCaught.ContainsKey(item.QualifiedItemId);
                if (spawn.IsBossFish && caught || All.Any(f => f.Id == item.QualifiedItemId)) continue;
                var fish = new Fish { Id = item.QualifiedItemId, Icon = ItemRegistry.Create(item.QualifiedItemId), Caught = caught, Now = true, When = "Any time" };
                if (!spawn.IgnoreFishDataRequirements && data.TryGetValue(item.ItemId, out string raw) && !Read(fish, raw.Split('/'), loc)) continue;
                int level = Math.Max(spawn.MinFishingLevel, 0);
                if (Game1.player.FishingLevel < level) { fish.Now = false; fish.When = $"Fishing level {level}"; }
                fish.Wanted = fish.Icon is StardewValley.Object o && BundleData.Needing(o).Count > 0;
                All.Add(fish);
            }
        }
    }

    /// <summary>Hours, weather and level from Data/Fish. False for things only a crab pot gets.</summary>
    static bool Read(Fish fish, string[] f, GameLocation loc)
    {
        if (ArgUtility.Get(f, 1) == "trap") return false;
        bool rain = loc.IsRainingHere();
        string sky = ArgUtility.Get(f, 7) ?? "both";
        fish.When = Hours(f);
        fish.Now = Open(f) && !(sky == "sunny" && rain) && !(sky == "rainy" && !rain);
        if (int.TryParse(ArgUtility.Get(f, 12), out int level) && Game1.player.FishingLevel < level) { fish.Now = false; fish.When = $"Fishing level {level}"; }
        return true;
    }

    static bool Open(string[] f)
    {
        var spans = ArgUtility.SplitBySpace(ArgUtility.Get(f, 5) ?? "");
        for (int i = 0; i + 1 < spans.Length; i += 2)
            if (int.TryParse(spans[i], out int from) && int.TryParse(spans[i + 1], out int to) && Game1.timeOfDay >= from && Game1.timeOfDay < to) return true;
        return spans.Length < 2;
    }

    /// <summary>"Until 11 am, from 7 pm, in the rain".</summary>
    public static string Hours(string[] f)
    {
        var spans = ArgUtility.SplitBySpace(ArgUtility.Get(f, 5) ?? "");
        var hours = new List<string>();
        for (int i = 0; i + 1 < spans.Length; i += 2)
        {
            if (!int.TryParse(spans[i], out int from) || !int.TryParse(spans[i + 1], out int to)) continue;
            hours.Add(from <= 600 && to >= 2600 ? "Any time" : to >= 2600 ? $"From {Clock(from)}" : from <= 600 ? $"Until {Clock(to)}" : $"{Clock(from)} - {Clock(to)}");
        }
        string sky = ArgUtility.Get(f, 7);
        return (hours.Count > 0 ? string.Join(", ", hours.Select((h, i) => i == 0 ? h : char.ToLower(h[0]) + h[1..])) : "Any time") + (sky == "rainy" ? ", in the rain" : sky == "sunny" ? ", no rain" : "");
    }

    static string Clock(int time)
    {
        int h = time / 100 % 24;
        return $"{(h % 12 == 0 ? 12 : h % 12)}{(time % 100 > 0 ? $":{time % 100:00}" : "")} {(h < 12 ? "am" : "pm")}";
    }

    public void Key(ref HashCode h) { h.Add(key); h.Add(All.Count); }
}
