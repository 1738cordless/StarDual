using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;

namespace ValleyDuo;

/// <summary>Every recipe you know, what you can make right now first, made with one tap.</summary>
public sealed class CraftPage : View, IForget
{
    readonly Scroll grid = new(), text = new();
    List<CraftingRecipe> recipes = new();
    readonly Dictionary<string, Item> icons = new();
    readonly HashSet<string> can = new();
    string pick;
    int known = -1, itemsKey;

    public void Forget() { recipes = new(); icons.Clear(); can.Clear(); pick = null; known = -1; grid.Y = 0; }
    public override void Opened() => known = -1;

    /// <summary>The list is only rebuilt when you learn something or open the page, so recipes don't jump around under your finger.</summary>
    public override void Tick()
    {
        if (known != Game1.player.craftingRecipes.Length)
        {
            known = Game1.player.craftingRecipes.Length;
            var all = new List<CraftingRecipe>();
            foreach (string name in CraftingRecipe.craftingRecipes.Keys)
                if (Game1.player.craftingRecipes.ContainsKey(name) && name != "Wedding Ring" || name == "Wedding Ring" && Game1.player.craftingRecipes.ContainsKey(name) && Game1.IsMultiplayer)
                    try { all.Add(new CraftingRecipe(name, false)); } catch (Exception) { }
            Count(all);
            recipes = all.OrderBy(c => can.Contains(c.name) ? 0 : 1).ToList();
            itemsKey = BagKey();
            S.Redraw();
        }
        else if (Game1.ticks % 10 == 0 && BagKey() is int k && k != itemsKey) { itemsKey = k; Count(recipes); S.Redraw(); }
    }

    static int BagKey()
    {
        var h = new HashCode();
        foreach (var i in Game1.player.Items) if (i != null) { h.Add(i.QualifiedItemId); h.Add(i.Stack); }
        return h.ToHashCode();
    }

    void Count(List<CraftingRecipe> all)
    {
        can.Clear();
        foreach (var r in all) if (r.doesFarmerHaveIngredientsInInventory()) can.Add(r.name);
    }

    Item Icon(CraftingRecipe r)
    {
        if (!icons.TryGetValue(r.name, out var item))
        {
            try { item = r.createItem(); } catch (Exception) { }
            icons[r.name] = item;
        }
        return item;
    }

    public override void Key(ref HashCode h) { h.Add(pick); h.Add(recipes.Count); }

    public override void Draw(SpriteBatch b, Rectangle r)
    {
        const int cell = 84;
        int cols = 6;
        var view = new Rectangle(r.X, r.Y, cols * cell, r.Height);
        if (recipes.Count == 0) { Ui.Text(b, "No recipes yet.", r.X + 14, r.Y + 14, Ui.Faint); return; }
        S.List(b, grid, view, (recipes.Count + cols - 1) / cols * cell, off =>
        {
            for (int i = 0; i < recipes.Count; i++)
            {
                var recipe = recipes[i];
                var c = new Rectangle(view.X + i % cols * cell, view.Y + i / cols * cell - off, cell - 4, cell - 4);
                if (!S.Visible(c)) continue;
                bool ok = can.Contains(recipe.name);
                Ui.SlotFrame(b, c, ok ? 1f : 0.6f);
                Ui.Item(b, Icon(recipe), c.X + 8, c.Y + 8, 64, ok ? 1f : 0.35f);
                if (recipe.name == (pick ?? recipes[0].name)) Ui.Cursor(b, Ui.Selected, c.X, c.Y, c.Width / 16f);
                S.Hot(c, () => { pick = recipe.name; text.Y = 0; Game1.playSound("smallSelect"); }, () => S.ShowInfo(Icon(recipe)));
            }
        });

        var card = new Rectangle(view.Right + 12, r.Y, r.Right - view.Right - 12, r.Height);
        Ui.Card(b, card);
        var now = recipes.FirstOrDefault(x => x.name == pick) ?? recipes[0];
        var made = Icon(now);
        Ui.SlotFrame(b, new Rectangle(card.X + 26, card.Y + 26, 80, 80));
        Ui.Item(b, made, card.X + 34, card.Y + 34);
        bool longName = Ui.Lines(now.DisplayName, card.Width - 146).Length > 2;
        Ui.Wrap(b, now.DisplayName, card.X + 120, card.Y + 24, card.Width - 146, longName ? 3 : 2, null, longName ? Ui.Small : Ui.Big);
        S.Hot(new Rectangle(card.X, card.Y, card.Width, 116), () => S.ShowInfo(made));
        bool enough = can.Contains(now.name);
        int buttons = 168;
        var inner = new Rectangle(card.X + 28, card.Y + 122, card.Width - 52, card.Height - 122 - buttons - 8);
        S.List(b, text, inner, now.recipeList.Count * 58 + 8, off =>
        {
            int y = inner.Y - off;
            foreach (var (id, need) in now.recipeList)
            {
                int have = Game1.player.getItemCount(id);
                var data = ItemRegistry.GetDataOrErrorItem(now.getSpriteIndexFromRawIndex(id));
                var src = data.GetSourceRect();
                float k = 48f / Math.Max(src.Width, src.Height);
                Ui.Icon(b, data.GetTexture(), src, inner.X + (48 - src.Width * k) / 2, y + (48 - src.Height * k) / 2, k);
                Ui.Text(b, Ui.Fit(now.getNameFromIndex(id), inner.Width - 60, Ui.Small), inner.X + 58, y - 2, have >= need ? Ui.Ink : Ui.Bad, Ui.Small);
                Ui.Text(b, $"{Math.Min(have, 9999)} / {need}", inner.X + 58, y + 24, have >= need ? Ui.Good : Ui.Bad, Ui.Small);
                y += 58;
            }
        });
        int by = card.Bottom - buttons - 6;
        S.Button(b, new Rectangle(card.X + 10, by, card.Width - 20, 82), now.numberProducedPerCraft > 1 ? $"Make {now.numberProducedPerCraft}" : "Make", () => Craft(now, 1), enough);
        S.Button(b, new Rectangle(card.X + 10, by + 86, card.Width - 20, 74), "Make 5", () => Craft(now, 5), enough);
    }

    /// <summary>The same steps as the game's crafting page, with the result going straight into the bag.</summary>
    void Craft(CraftingRecipe r, int times)
    {
        if (!S.CanAct()) return;
        int made = 0;
        for (int i = 0; i < times; i++)
        {
            if (!r.doesFarmerHaveIngredientsInInventory()) { if (made == 0) S.Say("You don't have everything for that yet"); break; }
            var item = r.createItem();
            if (!Game1.player.couldInventoryAcceptThisItem(item)) { S.Say("Your bag is full"); break; }
            r.consumeIngredients(null);
            Game1.player.addItemToInventoryBool(item);
            Game1.player.NotifyQuests(q => q.OnRecipeCrafted(r, item));
            if (Game1.player.craftingRecipes.ContainsKey(r.name)) Game1.player.craftingRecipes[r.name] += r.numberProducedPerCraft;
            made += r.numberProducedPerCraft;
        }
        if (made == 0) return;
        Game1.stats.checkForCraftingAchievements();
        Game1.playSound("coin");
        if (made > 1) S.Say($"Made {made}");
    }
}
