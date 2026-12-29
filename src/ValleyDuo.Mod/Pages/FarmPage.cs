using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;

namespace ValleyDuo;

/// <summary>Every crop, animal and machine you own, and what needs you today.</summary>
public sealed class FarmPage : View, IForget
{
    int part;
    string spot;
    readonly Scroll scroll = new();
    readonly FishData fish = new();

    public void Forget() { part = 0; scroll.Y = 0; spot = null; fish.Forget(); }
    public override void Tick() { if (part < 3) S.Farm.Refresh(); else if (part == 3) { S.Things.Refresh(); FindSeeds(); } else FindFish(); }
    public override void Key(ref HashCode h) { h.Add(part); h.Add(spot); if (part < 3) S.Farm.Key(ref h); else if (part == 3) { h.Add(S.Things.Print); h.Add(seedsFor); } else fish.Key(ref h); }

    string seedsFor;
    readonly List<(ItemFacts.Entry seed, Item crop, StardewValley.GameData.Crops.CropData data, int last)> seeds = new();

    /// <summary>What still ripens this season if it's planted today, then what's too late.</summary>
    void FindSeeds()
    {
        string now = $"{Game1.stats.DaysPlayed} {Game1.seasonIndex} {Game1.dayOfMonth}";
        if (now == seedsFor) return;
        seedsFor = now;
        seeds.Clear();
        foreach (var e in ItemFacts.All)
        {
            if (!e.Id.StartsWith("(O)") || !Game1.cropData.TryGetValue(e.Data.ItemId, out var data) || !data.Seasons.Contains(Game1.season) || string.IsNullOrEmpty(data.HarvestItemId)) continue;
            if (ItemRegistry.Create(data.HarvestItemId, allowNull: true) is Item crop) seeds.Add((e, crop, data, ItemFacts.LastDay(data)));
        }
        seeds.Sort((a, b) => (a.last < Game1.dayOfMonth).CompareTo(b.last < Game1.dayOfMonth) is var late && late != 0 ? late : a.last != b.last ? a.last.CompareTo(b.last) : string.Compare(a.seed.Name, b.seed.Name, StringComparison.CurrentCultureIgnoreCase));
    }

    void DrawSeeds(SpriteBatch b, Rectangle view)
    {
        Ui.Text(b, Ui.Fit($"{ItemFacts.Season(Game1.season)}, day {Game1.dayOfMonth}. Days are without Speed-Gro.", view.Width - 20, Ui.Small), view.X + 10, view.Y + 4, Ui.Faint, Ui.Small);
        view.Y += 40; view.Height -= 40;
        Rows(b, view, seeds.Count, "Nothing grows outside this season. The greenhouse doesn't mind.", (i, r) =>
        {
            var (seed, crop, data, last) = seeds[i];
            bool late = last < Game1.dayOfMonth;
            Ui.Card(b, r, late ? Ui.Off : Color.White);
            Ui.Item(b, seed.Data.ItemId is "495" or "496" or "497" or "498" ? seed.Icon : crop, r.X + 26, r.Y + 14, 64, late ? 0.6f : 1f);
            // Wild seeds grow into one of several plants, so their own name says more.
            Ui.Name(b, seed.Data.ItemId is "495" or "496" or "497" or "498" ? seed.Name : crop.DisplayName, r.X + 110, r.Center.Y - (S.Things.All.ContainsKey(seed.Id) ? 14 : 0), 270);
            if (S.Things.All.TryGetValue(seed.Id, out var own)) Ui.Text(b, $"{own.Count} {(own.Count == 1 ? "seed" : "seeds")}", r.X + 112, r.Y + 54, Ui.Good, Ui.Small);
            Ui.Text(b, $"{ItemFacts.Days(data)} days{(data.RegrowDays > 0 ? $", again in {data.RegrowDays}" : "")}", r.X + 400, r.Y + 33, Ui.Ink, Ui.Small);
            int left = last - Game1.dayOfMonth;
            Ui.Right(b, late ? "Too late" : last == 28 ? "Any day" : left == 0 ? "Last day!" : $"By day {last}", r.Right - 32, r.Y + 26, late ? Ui.Ink : left <= 3 && last != 28 ? Ui.Bad : Ui.Good);
            S.Hot(r, () => S.PageAs<AlmanacPage>("Almanac").Show(seed.Icon));
        });
    }

    void FindFish()
    {
        if (Game1.ticks % 15 != 0 && spot != null) return;
        if (spot == null) { spot = FishData.Spots().FirstOrDefault() ?? "Beach"; scroll.Y = 0; }
        fish.Refresh(spot);
    }

    public override void Draw(SpriteBatch b, Rectangle r)
    {
        var f = S.Farm;
        S.Switch(b, new Rectangle(r.X, r.Y, r.Width + 4, 72), new[] { "Crops", "Animals", "Machines", "Plant", "Fish" }, part, i => { part = i; scroll.Y = 0; spot = null; });
        var view = new Rectangle(r.X, r.Y + 84, r.Width, r.Height - 84);
        switch (part)
        {
            case 0: DrawCrops(b, f, view); break;
            case 1: DrawAnimals(b, f, view); break;
            case 2: DrawMachines(b, f, view); break;
            case 3: DrawSeeds(b, view); break;
            default: DrawFish(b, view); break;
        }
    }

    /// <summary>What bites at one spot, best first: catchable right now, then what you've never caught.</summary>
    void DrawFish(SpriteBatch b, Rectangle view)
    {
        var spots = FishData.Spots();
        int at = Math.Max(0, spots.IndexOf(spot));
        void Step(int by) { if (spots.Count == 0) return; spot = spots[(at + by + spots.Count) % spots.Count]; scroll.Y = 0; fish.Refresh(spot); Game1.playSound("smallSelect"); }
        Ui.Cursor(b, Ui.ArrowLeft, view.X + 10, view.Y + 6);
        Ui.Cursor(b, Ui.ArrowRight, view.Right - 58, view.Y + 6);
        S.Hot(new Rectangle(view.X, view.Y, view.Width / 2, 56), () => Step(-1), glow: false);
        S.Hot(new Rectangle(view.Center.X, view.Y, view.Width / 2, 56), () => Step(1), glow: false);
        string name = PeoplePage.Place(Game1.getLocationFromName(spot ?? "Beach"));
        if (spot == Game1.currentLocation?.Name) name += " (you're here)";
        Ui.Centered(b, name, new Rectangle(view.X + 70, view.Y, view.Width - 140, 56));
        view.Y += 62; view.Height -= 62;
        Rows(b, view, fish.All.Count, "Nothing bites here this season.", (i, r) =>
        {
            var f = fish.All[i];
            Ui.Card(b, r, f.Now ? Color.White : Ui.Off);
            Ui.Item(b, f.Icon, r.X + 26, r.Y + 14, 64, f.Now ? 1f : 0.6f);
            Ui.Name(b, f.Icon.DisplayName, r.X + 110, r.Center.Y, 300);
            int x = r.X + 430;
            if (!f.Caught) { Ui.Cursor(b, NewTag, x, r.Center.Y - 14, 3); }
            if (f.Wanted) Ui.Cursor(b, BundleMark, x + 66, r.Center.Y - 21, 3);
            Ui.Right(b, Ui.Fit(f.When, r.Right - 32 - x - 120, Ui.Small), r.Right - 32, r.Y + 33, f.Now ? Ui.Good : Ui.Ink, Ui.Small);
            S.Hot(r, () => S.ShowInfo(f.Icon));
        });
    }

    static readonly Rectangle NewTag = new(144, 440, 16, 8), BundleMark = new(331, 374, 15, 14);

    const int RowH = 100;

    void Rows(SpriteBatch b, Rectangle view, int count, string none, Action<int, Rectangle> row)
    {
        if (count == 0) { Ui.Wrap(b, none, view.X + 14, view.Y + 14, view.Width - 28, 3, Ui.Faint); return; }
        S.List(b, scroll, view, count * RowH, off =>
        {
            for (int i = 0; i < count; i++)
            {
                var r = new Rectangle(view.X, view.Y + i * RowH - off, view.Width, RowH - 8);
                if (S.Visible(r)) row(i, r);
            }
        });
    }

    void DrawCrops(SpriteBatch b, FarmData f, Rectangle view)
    {
        if (f.AllCrops.Count > 0)
        {
            string sum = f.Ready > 0 ? $"{f.Ready} ready" : "Nothing ready yet";
            sum += f.Dry > 0 ? $",  {f.Dry} dry" : ",  all watered";
            if (f.Dead > 0) sum += $",  {f.Dead} dead";
            Ui.Text(b, Ui.Fit(sum, view.Width - 16), view.X + 10, view.Y + 2, f.Dry > 0 ? Ui.Bad : f.Ready > 0 ? Ui.Good : Ui.Ink);
            view.Y += 52; view.Height -= 52;
        }
        Rows(b, view, f.AllCrops.Count, "Nothing planted right now.", (i, r) =>
        {
            var c = f.AllCrops[i];
            Ui.Card(b, r);
            Ui.Item(b, c.Icon, r.X + 26, r.Y + 14);
            Ui.Name(b, c.Icon?.DisplayName ?? "Crop", r.X + 110, r.Center.Y, 330);
            float right = r.Right - 32;
            if (c.Ready > 0) { Ui.Right(b, $"{c.Ready} ready", right, r.Y + 26, Ui.Good); right -= 190; }
            if (c.Growing > 0)
            {
                Ui.Right(b, c.Tree ? c.Growing == 1 ? "1 tree" : $"{c.Growing} trees" : $"{c.Growing} growing", right, r.Y + 20, Ui.Faint, Ui.Small);
                string next = c.NextIn == int.MaxValue ? "no fruit now" : c.NextIn == 1 ? "tomorrow" : $"in {c.NextIn} days";
                Ui.Right(b, (c.NextCount < c.Growing && c.NextCount > 0 ? $"{c.NextCount} " : "") + next, right, r.Y + 46, Ui.Ink, Ui.Small);
                right -= 180;
            }
            if (c.Dry > 0) Ui.Right(b, $"{c.Dry} dry", right, r.Y + 33, Ui.Bad, Ui.Small);
            if (c.Icon != null) S.Hot(r, () => S.ShowInfo(c.Icon));
        });
    }

    void DrawAnimals(SpriteBatch b, FarmData f, Rectangle view)
    {
        if (f.Animals > 0)
        {
            Ui.Text(b, f.ToPet.Count > 0 ? $"{f.ToPet.Count} of {f.Animals} still to pet" : $"All {f.Animals} petted today", view.X + 10, view.Y + 2, f.ToPet.Count > 0 ? Ui.Bad : Ui.Good);
            if (f.HayRoom > 0) Ui.Right(b, $"Hay {f.Hay} / {f.HayRoom}", view.Right - 14, view.Y + 2, f.Hay < f.Animals * 3 ? Ui.Bad : Ui.Ink);
            view.Y += 52; view.Height -= 52;
        }
        Rows(b, view, f.Pets.Count + f.ToPet.Count, f.Animals > 0 ? "Everyone is happy." : "No animals yet. Robin can build a coop or a barn.", (i, r) =>
        {
            if (i < f.Pets.Count)
            {
                var pet = f.Pets[i];
                Ui.Card(b, r);
                // The game's own portrait of this breed, as in its animals menu.
                Texture2D face = null; Rectangle from = default;
                try { pet.GetPetIcon(out string sheet, out from); face = Game1.content.Load<Texture2D>(sheet); } catch (Exception) { }
                if (face != null) Ui.Icon(b, face, from, r.X + 26, r.Y + 14, 4); else Ui.Icon(b, pet.Sprite.Texture, new Rectangle(0, 0, 32, 32), r.X + 26, r.Y + 8, 2);
                Ui.Name(b, pet.displayName, r.X + 110, r.Center.Y, 230);
                Ui.Hearts(b, pet.friendshipTowardFarmer.Value / 200, 5, r.X + 362, r.Y + 34);
                Ui.Right(b, "Waiting to be petted", r.Right - 32, r.Y + 33, Ui.Faint, Ui.Small);
                return;
            }
            var a = f.ToPet[i - f.Pets.Count];
            Ui.Card(b, r);
            var src = a.Sprite.SourceRect;
            src = new Rectangle(0, 0, a.Sprite.SpriteWidth, a.Sprite.SpriteHeight);
            float k = Math.Min(4f, 64f / Math.Max(src.Width, src.Height));
            k = k >= 1 ? MathF.Floor(k) : k;
            Ui.Icon(b, a.Sprite.Texture, src, r.X + 58 - src.Width * k / 2, r.Y + (r.Height - src.Height * k) / 2, k);
            Ui.Name(b, a.displayName, r.X + 110, r.Center.Y, 230);
            Ui.Hearts(b, a.friendshipTowardFarmer.Value / 200, 5, r.X + 362, r.Y + 34);
            Ui.Right(b, Ui.Fit(PeoplePage.Place(a.currentLocation), 300, Ui.Small), r.Right - 32, r.Y + 33, Ui.Faint, Ui.Small);
        });
    }

    void DrawMachines(SpriteBatch b, FarmData f, Rectangle view)
    {
        Rows(b, view, f.Machines.Count, "No machines set up yet. Craft a preserves jar, a keg or a furnace to get started.", (i, r) =>
        {
            var m = f.Machines[i];
            Ui.Card(b, r);
            Ui.Item(b, m.Icon, r.X + 26, r.Y + 14);
            Ui.Name(b, m.Icon?.DisplayName ?? "Machine", r.X + 110, r.Center.Y, 330);
            float right = r.Right - 32;
            if (m.Ready > 0) { Ui.Right(b, $"{m.Ready} ready", right, r.Y + 26, Ui.Good); right -= 180; }
            if (m.Busy > 0) { Ui.Right(b, $"{m.Busy} working", right, r.Y + 33, Ui.Ink, Ui.Small); right -= 135; }
            if (m.Idle > 0) Ui.Right(b, $"{m.Idle} empty", right, r.Y + 33, Ui.Faint, Ui.Small);
        });
    }
}
