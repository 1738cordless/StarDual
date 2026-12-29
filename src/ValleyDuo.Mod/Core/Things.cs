using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Locations;
using StardewValley.Objects;

namespace ValleyDuo;

/// <summary>Everything you own and which bag, chest, fridge or dresser it's in. Only read, never moved.</summary>
public sealed class Things
{
    public sealed class Spot { public string Place; public int Count; public GameLocation Loc; public Vector2? Tile; }
    public sealed class Kind { public Item Icon; public int Count; public readonly List<Spot> Spots = new(); }

    public readonly Dictionary<string, Kind> All = new();
    Dictionary<string, Item> icons = new();
    int countedAt = -9999, print, pause = 120;
    public double Took { get; private set; }

    /// <summary>Changes whenever the contents did.</summary>
    public int Print => print;
    public void Forget() { All.Clear(); icons.Clear(); countedAt = -9999; print = 0; pause = 120; Took = 0; }

    public void Refresh(bool now = false)
    {
        if (!Context.IsWorldReady || !now && Game1.ticks - countedAt < pause && Game1.ticks >= countedAt) return;
        countedAt = Game1.ticks;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        icons = All.ToDictionary(k => k.Key, k => k.Value.Icon);
        All.Clear();
        var seen = new HashSet<object>(ReferenceEqualityComparer.Instance);
        Look(Game1.player.Items, "Your bag", null, null, seen);
        Utility.ForEachLocation(loc =>
        {
            // The cellar exists long before the house has stairs to it.
            if (loc is Cellar && Game1.player.HouseUpgradeLevel < 3) return true;
            string place = PeoplePage.Place(loc);
            if (loc.GetFridge() is Chest fridge) Look(fridge.Items, $"Fridge, {place}", loc, loc.GetFridgePosition()?.ToVector2(), seen);
            foreach (var (tile, o) in loc.objects.Pairs)
                if (o is Chest { playerChest.Value: true } chest) Look(chest.GetItemsForPlayer(), $"{(chest.fridge.Value ? "Mini-Fridge" : chest.DisplayName)}, {place}", loc, tile, seen);
                else if (o?.heldObject.Value is Chest inside) Look(inside.Items, $"{o.DisplayName}, {place}", loc, tile, seen);
            foreach (var f in loc.furniture)
                if (f is StorageFurniture dresser) Look(dresser.heldItems, $"{dresser.DisplayName}, {place}", loc, f.TileLocation, seen);
            foreach (var building in loc.buildings)
                foreach (var held in building.buildingChests) Look(held.Items, $"{building.buildingType.Value}, {place}", loc, new Vector2(building.tileX.Value, building.tileY.Value), seen);
            return true;
        }, includeInteriors: true);
        var h = new HashCode();
        foreach (var (id, kind) in All) { h.Add(id); h.Add(kind.Count); h.Add(kind.Spots.Count); }
        print = h.ToHashCode();
        // The longer a count takes, the longer until the next, so a farm full of chests never makes the game stutter.
        // One slow count alone (the first always is) changes nothing.
        double before = Took;
        Took = clock.Elapsed.TotalMilliseconds;
        pause = (int)Math.Clamp(Math.Min(before, Took) * 20, 120, 600);
    }

    void Look(IEnumerable<Item> items, string place, GameLocation loc, Vector2? tile, HashSet<object> seen)
    {
        // Junimo chests all share one inside.
        if (items == null || !seen.Add(items)) return;
        foreach (var item in items)
        {
            if (item == null) continue;
            if (!All.TryGetValue(item.QualifiedItemId, out var kind)) All[item.QualifiedItemId] = kind = new Kind { Icon = icons.GetValueOrDefault(item.QualifiedItemId) ?? item.getOne() };
            kind.Count += item.Stack;
            var spot = kind.Spots.Count > 0 && kind.Spots[^1].Place == place && kind.Spots[^1].Tile == tile ? kind.Spots[^1] : null;
            if (spot == null) kind.Spots.Add(spot = new Spot { Place = place, Loc = loc, Tile = tile });
            spot.Count += item.Stack;
        }
    }

    /// <summary>"here, 5 left, 2 up" for a chest in the same place as you.</summary>
    public static string Way(Spot s)
    {
        if (s.Tile is not Vector2 t || s.Loc != Game1.currentLocation) return null;
        var d = t.ToPoint() - Game1.player.TilePoint;
        var way = new List<string>();
        if (d.X != 0) way.Add($"{Math.Abs(d.X)} {(d.X < 0 ? "left" : "right")}");
        if (d.Y != 0) way.Add($"{Math.Abs(d.Y)} {(d.Y < 0 ? "up" : "down")}");
        return way.Count > 0 ? string.Join(", ", way) + " of you" : "right here";
    }
}
