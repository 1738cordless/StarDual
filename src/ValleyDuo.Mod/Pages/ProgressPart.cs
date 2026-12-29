using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using StardewValley.Extensions;
using StardewValley.ItemTypeDefinitions;
using StardewValley.Locations;

namespace ValleyDuo;

/// <summary>How far along your collections are. Tapping one shows what's still missing.</summary>
public sealed class ProgressPart
{
    sealed class Goal { public string Name, Group, Page; public Action<SpriteBatch, int, int> Icon; public int Have, Of; public string Text; }

    readonly List<Goal> goals = new();
    string countedFor;

    public void Forget() { goals.Clear(); countedFor = null; }

    public void Key(ref HashCode h) => h.Add(countedFor);

    public void Tick()
    {
        var p = Game1.player;
        string now = $"{Game1.timeOfDay} {Game1.stats.DaysPlayed} {p.basicShipped.Count()} {p.fishCaught.Count()} {Game1.netWorldState.Value.MuseumPieces.Count()} {p.recipesCooked.Count()}";
        if (now == countedFor) return;
        countedFor = now;
        goals.Clear();
        var objects = ItemRegistry.GetObjectTypeDefinition().GetAllData().ToList();
        void Add(string name, string icon, int have, int of, string group = null, string page = null, string text = null)
        {
            var item = ItemRegistry.Create(icon, allowNull: true);
            goals.Add(new Goal { Name = name, Icon = (b, x, y) => Ui.Item(b, item, x, y, 56), Have = have, Of = of, Group = group, Page = page, Text = text });
        }
        int ship = objects.Count(ItemFacts.Ships), fish = objects.Count(ItemFacts.Catches);
        Add("Shipped", "(O)24", ship - objects.Count(ItemFacts.NotShipped), ship, "Never shipped");
        Add("Fish caught", "(O)145", fish - objects.Count(ItemFacts.NotCaught), fish, "Never caught");
        Add("Museum", "(O)96", Game1.netWorldState.Value.MuseumPieces.Values.Select(v => v).Distinct().Count(), objects.Count(d => LibraryMuseum.IsItemSuitableForDonation(d.QualifiedItemId, checkDonatedItems: false)), "Not in the museum");
        Add("Cooked", "(O)194", ItemFacts.Dishes.Count(d => p.recipesCooked.ContainsKey(d)), ItemFacts.Dishes.Count, "Never cooked");
        int crafts = Math.Max(1, CraftingRecipe.craftingRecipes.Count - 1);
        Add("Crafted", "(BC)130", CraftingRecipe.craftingRecipes.Keys.Count(k => k != "Wedding Ring" && p.craftingRecipes.TryGetValue(k, out int n) && n > 0), crafts, page: "Craft");
        int friends = 0, met = 0;
        foreach (var n in PeoplePage.Known()) { met++; if (p.friendshipData.TryGetValue(n.Name, out var f) && f.Points >= (n.datable.Value ? 2000 : 2500)) friends++; }
        goals.Add(new Goal { Name = "Best friends", Icon = (b, x, y) => Ui.Cursor(b, Ui.HeartFull, x + 7, y + 10, 6), Have = friends, Of = met, Page = "People" });
        Add("Stardrops", "(O)434", Utility.numStardropsFound(), 7);
        if (p.hasOrWillReceiveMail("Visited_Island") || Game1.netWorldState.Value.GoldenWalnutsFound > 0) Add("Golden Walnuts", "(O)73", Math.Min(130, Game1.netWorldState.Value.GoldenWalnutsFound), 130);
        else Add("Mine floors", "(T)Pickaxe", Math.Min(120, p.deepestMineLevel), 120);
    }

    public void Draw(Shell s, SpriteBatch b, Rectangle r)
    {
        const int cols = 2;
        int rows = Math.Max(4, (goals.Count + cols - 1) / cols), gap = 8, w = (r.Width - gap) / cols, h = (r.Height - gap * (rows - 1)) / rows;
        for (int i = 0; i < goals.Count; i++)
        {
            var g = goals[i];
            var c = new Rectangle(r.X + i % cols * (w + gap), r.Y + i / cols * (h + gap), w, h);
            Ui.Card(b, c);
            g.Icon(b, c.X + 28, c.Center.Y - 28);
            int x = c.X + 100, tw = c.Right - 30 - x;
            bool done = g.Of > 0 && g.Have >= g.Of;
            string count = g.Text ?? $"{g.Have} / {g.Of}";
            Ui.Text(b, g.Name, x, c.Center.Y - 46, done ? Ui.Good : Ui.Ink);
            Ui.Right(b, count, c.Right - 30, c.Center.Y + 12, Ui.Faint, Ui.Small);
            var track = new Rectangle(x, c.Center.Y + 18, tw - (int)Ui.Size("000 / 000", Ui.Small).X - 14, 16);
            Ui.Fill(b, track, Theme.Edge * 0.4f);
            float part = g.Of > 0 ? Math.Clamp(g.Have / (float)g.Of, 0f, 1f) : 0f;
            Ui.Fill(b, new Rectangle(track.X, track.Y, (int)(track.Width * part), track.Height), Theme.Tone(done ? new Color(255, 180, 40) : new Color(84, 176, 44)));
            if (g.Group != null) s.Hot(c, () => s.PageAs<AlmanacPage>("Almanac").ShowGroup(g.Group));
            else if (g.Page != null) s.Hot(c, () => s.Open(g.Page));
        }
    }
}
