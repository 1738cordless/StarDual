using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewValley;
using StardewValley.TerrainFeatures;
using SObject = StardewValley.Object;

namespace ValleyDuo;

public sealed partial class Shell
{
    public readonly FarmData Farm = new();
    public readonly Things Things = new();

    public void NewDay()
    {
        Farm.Stale = true;
        // Reading the game's shops and machines takes a moment; better now than when the Almanac opens.
        try { if (ItemRegistry.GetData("(O)24") is { } parsnip) { ItemFacts.Found(parsnip).Count(); ItemFacts.MadeIn(parsnip.QualifiedItemId); _ = ItemFacts.All.Count; } }
        catch (Exception ex) { Monitor.LogOnce($"Couldn't get the Almanac ready: {ex.Message}", StardewModdingAPI.LogLevel.Debug); }
        Redraw();
    }

    public void Forget()
    {
        foreach (var v in pages.Values) (v as IForget)?.Forget();
        dial = null; infoItem = null; numpadMax = 0; typing = null; toast = null;
        Farm.Clear();
        Things.Forget(); ItemFacts.Forget();
        broken.Clear();
        Redraw();
    }

    /// <summary>The second screen isn't there: put back anything hidden on the top screen by hand.</summary>
    public void TopIsWhole() => (title as TitleView)?.ShowTopButtons();
}

/// <summary>Pages that remember people, items or places from the loaded save.</summary>
public interface IForget { void Forget(); }

/// <summary>What's growing, making and waiting on your land. Counted at most every two seconds, and only while a page shows it.</summary>
public sealed class FarmData
{
    public sealed class Crops { public string Id; public Item Icon; public int Ready, Growing, Dry, NextIn = int.MaxValue, NextCount, Resting; public bool Outdoors, Tree; }
    public sealed class Machine { public string Id; public Item Icon; public int Ready, Busy, Idle; public string Next; }

    public readonly List<Crops> AllCrops = new();
    public readonly List<Machine> Machines = new();
    public readonly List<FarmAnimal> ToPet = new();
    public readonly List<StardewValley.Characters.Pet> Pets = new();
    public int Ready, Dry, Animals, MachinesReady, Dead, Hay, HayRoom;
    public bool Stale = true;
    int countedAt = -9999, pause = 120;
    public double Took { get; private set; }

    public void Clear() { AllCrops.Clear(); Machines.Clear(); ToPet.Clear(); Pets.Clear(); Hay = HayRoom = 0; Ready = Dry = Animals = MachinesReady = Dead = 0; Stale = true; }

    /// <summary>Counts again if it's been a while. True when it did.</summary>
    public bool Refresh()
    {
        if (!Context.IsWorldReady || !Stale && Game1.ticks - countedAt < pause && Game1.ticks >= countedAt) return false;
        countedAt = Game1.ticks;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        Clear();
        Stale = false;
        var crops = new Dictionary<string, Crops>();
        var machines = new Dictionary<string, Machine>();
        Utility.ForEachLocation(loc =>
        {
            // The cellar exists, full of casks, long before the house has stairs to it.
            if (loc is StardewValley.Locations.Cellar && Game1.player.HouseUpgradeLevel < 3) return true;
            bool mine = loc.IsFarm || loc.IsGreenhouse || loc is StardewValley.Locations.IslandWest;
            if (mine)
                foreach (var feature in loc.terrainFeatures.Values)
                    if (feature is HoeDirt dirt) Count(dirt, loc, crops);
            foreach (var feature in loc.terrainFeatures.Values) if (feature is FruitTree tree) Count(tree, crops);
            foreach (var npc in loc.characters)
                if (npc is StardewValley.Characters.Pet pet && !(pet.lastPetDay.TryGetValue(Game1.player.UniqueMultiplayerID, out int last) && last == Game1.Date.TotalDays)) Pets.Add(pet);
            foreach (var o in loc.objects.Values)
            {
                if (o is StardewValley.Objects.IndoorPot pot) { if (pot.hoeDirt.Value != null) Count(pot.hoeDirt.Value, loc, crops); }
                else if (o != null && o.bigCraftable.Value) Count(o, machines);
            }
            foreach (var animal in loc.animals.Values)
            {
                Animals++;
                if (!animal.wasPet.Value && !animal.wasAutoPet.Value) ToPet.Add(animal);
            }
            return true;
        }, includeInteriors: true);
        try { Hay = Game1.getFarm().piecesOfHay.Value; HayRoom = Game1.getFarm().GetHayCapacity(); } catch (Exception) { }
        AllCrops.AddRange(crops.Values.OrderByDescending(c => c.Ready).ThenBy(c => c.NextIn).ThenBy(c => c.Icon?.DisplayName));
        Machines.AddRange(machines.Values.OrderByDescending(m => m.Ready).ThenBy(m => m.Icon?.DisplayName));
        double before = Took;
        Took = clock.Elapsed.TotalMilliseconds;
        pause = (int)Math.Clamp(Math.Min(before, Took) * 20, 120, 600);
        return true;
    }

    /// <summary>Fruit trees sit in the same list as crops, under their fruit.</summary>
    static void Count(FruitTree tree, Dictionary<string, Crops> all)
    {
        if (tree.stump.Value) return;
        string id = tree.fruit.FirstOrDefault()?.QualifiedItemId ?? tree.GetData()?.Fruit?.FirstOrDefault()?.ItemId;
        if (string.IsNullOrEmpty(id)) return;
        string key = "tree " + id;
        if (!all.TryGetValue(key, out var c)) all[key] = c = new Crops { Id = key, Icon = ItemRegistry.Create(id, allowNull: true), Tree = true };
        if (tree.fruit.Count > 0) { c.Ready += tree.fruit.Count; return; }
        c.Growing++;
        int days = tree.daysUntilMature.Value > 0 ? tree.daysUntilMature.Value : 0;
        if (days == 0) { c.Resting++; return; }
        if (days < c.NextIn) { c.NextIn = days; c.NextCount = 1; } else if (days == c.NextIn) c.NextCount++;
    }

    void Count(HoeDirt dirt, GameLocation loc, Dictionary<string, Crops> all)
    {
        if (dirt.crop is not Crop crop) return;
        if (crop.dead.Value) { Dead++; return; }
        string id = crop.indexOfHarvest.Value;
        if (crop.forageCrop.Value || string.IsNullOrEmpty(id)) return;
        if (!all.TryGetValue(id, out var c)) all[id] = c = new Crops { Id = id, Icon = ItemRegistry.Create(id, allowNull: true) };
        if (dirt.readyForHarvest()) { c.Ready++; Ready++; return; }
        c.Growing++;
        if (loc is Farm && crop.GetData()?.Seasons?.Contains((Season)((Game1.seasonIndex + 1) % 4)) == false) c.Outdoors = true;
        if (dirt.needsWatering() && !dirt.isWatered() && !(loc.IsOutdoors && loc.IsRainingHere())) { c.Dry++; Dry++; }
        int days = DaysLeft(crop);
        if (days < c.NextIn) { c.NextIn = days; c.NextCount = 1; } else if (days == c.NextIn) c.NextCount++;
    }

    /// <summary>Days until harvest if it's watered every day.</summary>
    static int DaysLeft(Crop crop)
    {
        if (crop.fullyGrown.Value) return Math.Max(1, crop.dayOfCurrentPhase.Value);
        int days = -crop.dayOfCurrentPhase.Value;
        for (int i = crop.currentPhase.Value; i < crop.phaseDays.Count - 1; i++) days += crop.phaseDays[i];
        return Math.Max(1, days);
    }

    void Count(SObject o, Dictionary<string, Machine> all)
    {
        if (o.GetMachineData() == null || o.QualifiedItemId is "(BC)105" or "(BC)264" && o.heldObject.Value == null) return;
        if (!all.TryGetValue(o.QualifiedItemId, out var m)) all[o.QualifiedItemId] = m = new Machine { Id = o.QualifiedItemId, Icon = ItemRegistry.Create(o.QualifiedItemId, allowNull: true) };
        if (o.readyForHarvest.Value) { m.Ready++; MachinesReady++; }
        else if (o.heldObject.Value != null && o.MinutesUntilReady > 0) m.Busy++;
        else m.Idle++;
    }

    public void Key(ref HashCode h)
    {
        h.Add(Pets.Count); h.Add(Hay); h.Add(Ready); h.Add(Dry); h.Add(Animals); h.Add(ToPet.Count); h.Add(MachinesReady); h.Add(Dead); h.Add(AllCrops.Count);
        foreach (var c in AllCrops) { h.Add(c.Id); h.Add(c.Ready); h.Add(c.Growing); }
        foreach (var m in Machines) { h.Add(m.Id); h.Add(m.Ready); h.Add(m.Busy); h.Add(m.Idle); }
    }
}
