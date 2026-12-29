using System;
using System.Collections.Generic;
using System.Linq;
using StardewValley;
using StardewValley.Locations;
using StardewValley.Menus;
using SObject = StardewValley.Object;

namespace ValleyDuo;

/// <summary>What the Community Center still needs, read from the save's own bundle list (so remixed and modded bundles are right).</summary>
public static class BundleData
{
    public sealed class Need { public string Id; public int Category, Count, Quality; public bool Done; public Item Icon; }
    public sealed class Bundle { public string Name, Room; public int Pick, Given; public List<Need> Needs = new(); public bool Money; }

    /// <summary>Why there's nothing to show, or null when there is.</summary>
    public static string Closed()
    {
        if (Game1.MasterPlayer.mailReceived.Contains("JojaMember")) return "You signed up with Joja, so there are no bundles to fill.";
        if (!Game1.player.hasOrWillReceiveMail("canReadJunimoText")) return "The Community Center holds a secret. Keep exploring the valley to find out what it is.";
        if (Game1.getLocationFromName("CommunityCenter") is not CommunityCenter cc) return "There are no bundles in this save.";
        return cc.areAllAreasComplete() ? "Every bundle is done. The Junimos are happy!" : null;
    }

    /// <summary>Unfinished bundles in rooms you've unlocked, in the order the rooms open.</summary>
    public static List<Bundle> Open(bool icons)
    {
        var list = new List<Bundle>();
        if (Game1.getLocationFromName("CommunityCenter") is not CommunityCenter cc) return list;
        var done = cc.bundlesDict();
        foreach (var (key, value) in Game1.netWorldState.Value.BundleData)
        {
            var k = key.Split('/');
            var parts = value.Split('/');
            if (k.Length < 2 || parts.Length < 3 || !int.TryParse(k[1], out int index) || !done.TryGetValue(index, out var given)) continue;
            int area = CommunityCenter.getAreaNumberFromName(k[0]);
            if (area < 0 || !cc.shouldNoteAppearInArea(area)) continue;
            var asks = ArgUtility.SplitBySpace(parts[2]);
            var bundle = new Bundle { Room = CommunityCenter.getAreaDisplayNameFromNumber(area), Name = parts.Length > 6 && parts[6].Length > 0 ? parts[6] : parts[0] };
            for (int i = 0; i + 2 < asks.Length; i += 3)
            {
                var need = new Need { Done = i / 3 < given.Length && given[i / 3] };
                int.TryParse(asks[i + 1], out need.Count);
                int.TryParse(asks[i + 2], out need.Quality);
                if (asks[i] == "-1") { bundle.Money = true; need.Id = "-1"; }
                else if (asks[i].StartsWith('-')) int.TryParse(asks[i], out need.Category);
                else need.Id = ItemRegistry.QualifyItemId(asks[i]) ?? asks[i];
                if (need.Done) bundle.Given++;
                if (icons && need.Id != "-1")
                {
                    string id = need.Id ?? JunimoNoteMenu.GetRepresentativeItemId(new BundleIngredientDescription(asks[i], need.Count, need.Quality, need.Done));
                    need.Icon = ItemRegistry.Create(id, Math.Max(1, need.Count), need.Quality, allowNull: true);
                }
                bundle.Needs.Add(need);
            }
            bundle.Pick = parts.Length > 4 && int.TryParse(parts[4], out int pick) && pick > 0 ? pick : bundle.Needs.Count;
            if (bundle.Given < bundle.Pick) list.Add(bundle);
        }
        return list;
    }

    public static bool Takes(Need need, Item item) => !need.Done && item is SObject o && !o.bigCraftable.Value && o.Quality >= need.Quality
        && (need.Id != null ? need.Id == o.QualifiedItemId : need.Category != 0 && need.Category == o.Category);

    /// <summary>Names of the bundles that would take this item.</summary>
    public static List<string> Needing(SObject o)
    {
        try { return Closed() != null ? new() : Open(icons: false).Where(b => b.Needs.Any(n => Takes(n, o))).Select(b => b.Name).Distinct().ToList(); }
        catch (Exception) { return new(); }
    }
}
