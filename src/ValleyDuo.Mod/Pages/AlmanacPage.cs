using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using StardewValley.Extensions;
using StardewValley.Locations;
using SObject = StardewValley.Object;

namespace ValleyDuo;

/// <summary>Look anything up, or find what you own and which chest it's in. Tap an item inside an entry to go to it.</summary>
public sealed class AlmanacPage : View, IForget
{
    bool mine;
    int group;
    string search = "", pick;
    readonly Stack<string> back = new();
    readonly Scroll grid = new(), page = new();
    List<ItemFacts.Entry> shown = new();
    readonly Dictionary<string, ItemFacts.Entry> known = new();
    string shownFor;

    public void Forget() { mine = false; group = 0; search = ""; pick = null; back.Clear(); shown = new(); shownFor = null; known.Clear(); blocks.Clear(); blocksFor = null; grid.Y = page.Y = 0; }

    public override void Opened() { S.Things.Refresh(true); shownFor = null; blocksFor = null; }

    public override void Tick()
    {
        S.Things.Refresh();
        S.Farm.Refresh();
        Filter();
    }

    public override void Key(ref HashCode h) { h.Add(mine); h.Add(group); h.Add(search); h.Add(pick); h.Add(S.Things.Print); h.Add(Game1.currentLocation?.NameOrUniqueName); if (Way) h.Add(Game1.player.TilePoint); }

    /// <summary>The entry on show tells the way to a chest here, so it follows your steps.</summary>
    bool Way => pick != null && S.Things.All.TryGetValue(pick, out var k) && k.Spots.Any(s => s.Loc != null && s.Loc == Game1.currentLocation);

    /// <summary>Opens the page on one item.</summary>
    public void Show(Item item)
    {
        if (item == null) return;
        mine = false; group = 0; search = ""; back.Clear();
        S.Open("Almanac");
        Go(item.QualifiedItemId, false);
        shownFor = null; Filter();
        int at = shown.FindIndex(e => e.Id == pick);
        if (at >= 0) grid.Y = Math.Max(0, at / Cols * Cell - Cell);
    }

    /// <summary>Opens the page on one kind of thing, like everything you never shipped.</summary>
    public void ShowGroup(string name) { mine = false; group = Math.Max(0, Array.FindIndex(ItemFacts.Groups, g => g.name == name)); search = ""; pick = null; back.Clear(); grid.Y = 0; S.Open("Almanac"); }

    void Go(string id, bool remember = true)
    {
        if (id == null || id == pick) return;
        if (remember && pick != null) back.Push(pick);
        pick = id; page.Y = 0; page.Speed = 0;
    }

    void Filter()
    {
        string key = $"{mine} {group} {search} {(mine ? S.Things.Print : 0)} {Game1.dayOfMonth}";
        if (key == shownFor) return;
        shownFor = key;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        IEnumerable<ItemFacts.Entry> from = ItemFacts.All;
        if (mine) from = S.Things.All.Select(t => Entry(t.Key)).Where(e => e != null).OrderBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase);
        var has = ItemFacts.Groups[group].has;
        bool Fits(ItemFacts.Entry e) { try { return has(e.Data); } catch (Exception) { return false; } }
        shown = from.Where(e => Fits(e) && (search.Length == 0 || e.Name.Contains(search, StringComparison.CurrentCultureIgnoreCase))).ToList();
        if (search.Length > 0) shown = shown.OrderBy(e => e.Name.StartsWith(search, StringComparison.CurrentCultureIgnoreCase) ? 0 : 1).ToList();
        if (pick == null || search.Length > 0 && !shown.Any(e => e.Id == pick)) { back.Clear(); pick = null; Go(shown.FirstOrDefault()?.Id, false); }
        if (S.Config.Diagnostics) S.Monitor.Log($"Almanac list: {shown.Count} in {clock.ElapsedMilliseconds} ms.", StardewModdingAPI.LogLevel.Info);
    }

    ItemFacts.Entry Entry(string id)
    {
        if (id == null) return null;
        if (!known.TryGetValue(id, out var e))
        {
            e = ItemFacts.All.FirstOrDefault(x => x.Id == id);
            if (e == null && ItemRegistry.GetData(id) is { } d) e = new ItemFacts.Entry { Id = id, Name = d.DisplayName, Data = d };
            known[id] = e;
        }
        return e;
    }

    // ---------- the list ----------

    const int Cols = 5, Cell = 74;

    public override void Draw(SpriteBatch b, Rectangle r)
    {
        S.Switch(b, new Rectangle(r.X, r.Y, r.Width + 4, 72), new[] { "Look up", "What I have" }, mine ? 1 : 0, i => { mine = i == 1; grid.Y = 0; pick = null; back.Clear(); S.Things.Refresh(true); shownFor = null; });
        int y = r.Y + 80, left = Cols * Cell;

        var find = new Rectangle(r.X, y, left - 4, 72);
        Ui.Card(b, find, search.Length > 0 || S.Typing ? Ui.Lit : null);
        Ui.Cursor(b, Glass, find.X + 20, find.Y + 18, 3);
        Ui.Text(b, search.Length > 0 || S.Typing ? Ui.Fit(search + (S.Typing ? "_" : ""), find.Width - 140) : "Search", find.X + 72, find.Y + 15, search.Length > 0 || S.Typing ? Ui.Ink : Ui.Faint);
        S.Hot(find, () => { Game1.playSound("smallSelect"); S.Type(search, t => { search = t; grid.Y = 0; Filter(); }); });
        if (search.Length > 0)
        {
            var clear = new Rectangle(find.Right - 66, find.Y, 66, 72);
            Ui.Cursor(b, Cross, clear.X + 14, clear.Y + 20, 3);
            S.Hot(clear, () => { search = ""; S.StopTyping(); grid.Y = 0; Filter(); Game1.playSound("bigDeSelect"); }, glow: false);
        }

        var kind = new Rectangle(r.X + left + 8, y, r.Width - left - 8, 72);
        Ui.Card(b, kind);
        void Step(int by) { group = (group + by + ItemFacts.Groups.Length) % ItemFacts.Groups.Length; grid.Y = 0; pick = null; back.Clear(); Game1.playSound("smallSelect"); }
        Ui.Cursor(b, Ui.ArrowLeft, kind.X + 20, kind.Y + 14);
        Ui.Cursor(b, Ui.ArrowRight, kind.Right - 68, kind.Y + 14);
        Ui.Centered(b, group > 0 && shown.Count > 0 ? $"{ItemFacts.Groups[group].name} ({shown.Count})" : ItemFacts.Groups[group].name, new Rectangle(kind.X + 76, kind.Y, kind.Width - 152, kind.Height));
        S.Hot(new Rectangle(kind.X, kind.Y, kind.Width / 2, kind.Height), () => Step(-1), glow: false);
        S.Hot(new Rectangle(kind.Center.X, kind.Y, kind.Width / 2, kind.Height), () => Step(1), glow: false);

        y += 80;
        var view = new Rectangle(r.X, y, left, r.Bottom - y);
        if (shown.Count == 0) Ui.Wrap(b, Nothing(), view.X + 10, view.Y + 12, view.Width - 24, 5, Ui.Faint);
        else S.List(b, grid, view, (shown.Count + Cols - 1) / Cols * Cell, off =>
        {
            for (int i = Math.Max(0, off / Cell * Cols); i < shown.Count; i++)
            {
                var c = new Rectangle(view.X + i % Cols * Cell, view.Y + i / Cols * Cell - off, Cell - 6, Cell - 6);
                if (c.Y > view.Bottom) break;
                var e = shown[i];
                Ui.SlotFrame(b, c);
                if (mine && S.Things.All.TryGetValue(e.Id, out var own))
                {
                    Ui.Item(b, own.Icon, c.X + 4, c.Y + 2, 60);
                    if (own.Count > 1) Utility.drawTinyDigits(own.Count, b, new Vector2(c.Right - Utility.getWidthOfTinyDigitString(own.Count, 3f) - 2, c.Bottom - 20), 3f, 1f, Color.White);
                }
                else Ui.Item(b, e.Icon, c.X + 4, c.Y + 4, 60);
                if (e.Id == pick) Ui.Frame(b, c, Ui.Good);
                S.Hot(c, () => { Go(e.Id, false); back.Clear(); Game1.playSound("smallSelect"); }, () => S.ShowInfo(e.Icon));
            }
        });
        DrawEntry(b, new Rectangle(r.X + left + 8, y, r.Width - left - 8, r.Bottom - y));
    }

    static readonly Rectangle Glass = new(80, 0, 13, 13), Cross = new(337, 494, 12, 12);

    string Nothing() => search.Length > 0 ? $"Nothing called \"{search}\"." : ItemFacts.Groups[group].name.StartsWith("N") ? mine ? "Nothing you have is missing from this list." : "All done. Nothing is missing!" : "Nothing here yet.";

    // ---------- one entry ----------

    /// <summary>A piece of an entry: its height, and how to draw it at a given height on the screen.</summary>
    readonly record struct Block(int H, Action<SpriteBatch, int, int> Draw);
    readonly List<Block> blocks = new();
    string blocksFor;

    void DrawEntry(SpriteBatch b, Rectangle r)
    {
        Ui.Card(b, r);
        if (Entry(pick) is not { } e) { Ui.Wrap(b, "Pick something to read about it.", r.X + 28, r.Y + 28, r.Width - 56, 3, Ui.Faint); return; }
        int x = r.X + 26, w = r.Width - 52;
        S.Things.All.TryGetValue(e.Id, out var own);
        string key = $"{e.Id} {S.Things.Print} {Game1.dayOfMonth} {Game1.seasonIndex} {w} {(Way ? Game1.player.TilePoint : default)} {Game1.currentLocation?.NameOrUniqueName}";
        if (key != blocksFor)
        {
            blocksFor = key;
            blocks.Clear();
            var clock = System.Diagnostics.Stopwatch.StartNew();
            try { Build(e, own, w); }
            catch (Exception ex) { S.Monitor.LogOnce($"Couldn't read everything about {e.Name}: {ex}", StardewModdingAPI.LogLevel.Debug); }
            if (S.Config.Diagnostics) S.Monitor.Log($"Almanac entry {e.Name}: {clock.ElapsedMilliseconds} ms.", StardewModdingAPI.LogLevel.Info);
        }

        Ui.SlotFrame(b, new Rectangle(x, r.Y + 22, 80, 80));
        Ui.Item(b, e.Icon, x + 8, r.Y + 30);
        int tx = x + 96, tw = r.Right - 26 - tx - (back.Count > 0 ? 60 : 0);
        Ui.Name(b, e.Name, tx, r.Y + 44, tw);
        int price = 0;
        try { price = e.Icon?.sellToStorePrice() ?? 0; } catch (Exception) { }
        if (price > 0) { Ui.Cursor(b, Ui.Coin, tx, r.Y + 74, 3); Ui.Text(b, Utility.getNumberWithCommas(price), tx + 34, r.Y + 75, Ui.Faint, Ui.Small); }
        string what = "";
        try { what = e.Icon?.getCategoryName() ?? ""; } catch (Exception) { }
        Ui.Text(b, Ui.Fit(what, tw - 130, Ui.Small), tx + (price > 0 ? 130 : 0), r.Y + 75, Ui.Faint, Ui.Small);
        if (back.Count > 0)
        {
            Ui.Cursor(b, Ui.ArrowLeft, r.Right - 72, r.Y + 26);
            S.Hot(new Rectangle(r.Right - 92, r.Y + 8, 84, 84), () => { pick = back.Pop(); page.Y = 0; Game1.playSound("shwip"); }, glow: false);
        }
        var view = new Rectangle(x, r.Y + 112, w, r.Bottom - 18 - (r.Y + 112));
        S.List(b, page, view, blocks.Sum(k => k.H), off =>
        {
            int y = view.Y - off;
            foreach (var block in blocks)
            {
                if (y + block.H > view.Y && y < view.Bottom) block.Draw(b, view.X, y);
                y += block.H;
            }
        });
    }

    static int Line => Ui.Small.LineSpacing;

    void Say(string text, int w, Color? c = null, int gap = 6)
    {
        var lines = Ui.Lines(text, w - 8, Ui.Small);
        blocks.Add(new Block(lines.Length * Line + gap, (b, x, y) => { for (int i = 0; i < lines.Length; i++) Ui.Text(b, lines[i].TrimEnd(), x, y + i * Line, c, Ui.Small); }));
    }

    void Head(string text, int w) => blocks.Add(new Block(Line + 14, (b, x, y) => { Ui.Rule(b, x, y + 2, w - 12); Ui.Text(b, text, x, y + 12, Ui.Faint, Ui.Small); }));

    /// <summary>One item with a line of text; tapping it opens its own entry.</summary>
    void Item(Item icon, string text, string right, int w, Color? c = null)
    {
        if (icon == null) return;
        blocks.Add(new Block(54, (b, x, y) =>
        {
            Ui.Item(b, icon, x, y + 1, 48);
            float rw = right.Length > 0 ? Ui.Size(right, Ui.Small).X + 16 : 0;
            Ui.Text(b, Ui.Fit(text, w - 72 - rw, Ui.Small), x + 60, y + 13, c, Ui.Small);
            if (right.Length > 0) Ui.Right(b, right, x + w - 12, y + 13, c ?? Ui.Faint, Ui.Small);
            var row = new Rectangle(x, y, w - 8, 52);
            S.Hot(row, () => { Go(icon.QualifiedItemId); Game1.playSound("smallSelect"); });
        }));
    }

    void Build(ItemFacts.Entry e, Things.Kind own, int w)
    {
        var d = e.Data;
        var item = e.Icon;
        string about = "";
        try { about = (item?.getDescription() ?? d.Description ?? "").Replace("\r", "").Replace('\n', ' '); } catch (Exception) { }
        about = System.Text.RegularExpressions.Regex.Replace(about, " +", " ").Trim();

        // Where yours are comes first: that's usually the question.
        if (own != null)
        {
            Say($"You have {own.Count}", w, Ui.Good, 2);
            foreach (var spot in own.Spots.OrderBy(s => s.Loc == null ? 0 : s.Loc == Game1.currentLocation ? 1 : 2).Take(8))
                Say($"{spot.Count} in {char.ToLower(spot.Place[0])}{spot.Place[1..]}{(Things.Way(spot) is string way ? $" ({way})" : "")}", w, null, 2);
            if (own.Spots.Count > 8) Say($"and {own.Spots.Count - 8} more places", w, Ui.Faint);
            blocks.Add(new Block(6, (_, _, _) => { }));
        }
        if (about.Length > 0) Say(about, w, Ui.Faint);

        var todo = new List<string>();
        if (ItemFacts.NotShipped(d)) todo.Add("You've never shipped this.");
        if (ItemFacts.NotCaught(d)) todo.Add("You've never caught this.");
        if (ItemFacts.NotCooked(d)) todo.Add("You've never cooked this.");
        if (d.HasTypeObject() && LibraryMuseum.IsItemSuitableForDonation(d.QualifiedItemId)) todo.Add("The museum doesn't have this yet.");
        if (item is SObject o && BundleData.Needing(o) is { Count: > 0 } bundles) todo.Add("For the " + string.Join(", ", bundles) + (bundles.Count > 1 ? " bundles." : " bundle."));
        foreach (string t in todo) Say(t, w, Ui.Bad, 4);

        // Growing it.
        var (seed, crop) = ItemFacts.Crop(d);
        if (crop != null)
        {
            Head("Growing", w);
            foreach (string s in ItemFacts.Growing(crop)) Say(s, w);
            string other = seed == d.ItemId ? crop.HarvestItemId : seed;
            if (other != null && Entry(ItemRegistry.QualifyItemId(other)) is { } link && link.Id != e.Id) Item(link.Icon, link.Name, seed == d.ItemId ? "grows into" : "from", w);
        }
        if (ItemFacts.Tree(d) is string tree) { Head("Growing", w); Say(tree, w); }

        var found = ItemFacts.Found(d).ToList();
        if (found.Count > 0) { Head("Where to get it", w); foreach (string s in found) Say(s, w); }

        var made = ItemFacts.MadeIn(e.Id);
        if (made.Count > 0) { Head("Made in a machine", w); foreach (string s in made) Say(s, w); }

        if (ItemFacts.RecipeFor(e.Id) is CraftingRecipe recipe)
        {
            Head(ItemFacts.Knows(recipe) ? recipe.isCookingRecipe ? "Cooked from" : "Made from" : "Made from (recipe not learned yet)", w);
            foreach (var (id, need) in recipe.recipeList)
            {
                string spriteId = null, name = id;
                try { spriteId = recipe.getSpriteIndexFromRawIndex(id); name = recipe.getNameFromIndex(id); } catch (Exception) { }
                int have = S.Things.All.Where(t => CraftingRecipe.ItemMatchesForCrafting(t.Value.Icon, id)).Sum(t => t.Value.Count);
                Item(spriteId == null ? null : Entry(ItemRegistry.QualifyItemId(spriteId))?.Icon, name, $"{have} / {need}", w, have >= need ? Ui.Good : null);
            }
        }

        if (item != null && ItemFacts.Products(item, S.Farm) is { Count: > 0 } products)
        {
            Head("Machines turn it into", w);
            foreach (var p in products)
            {
                int worth = p.Makes.sellToStorePrice() * p.Makes.Stack;
                Item(p.Makes, (p.Makes.Stack > 1 ? p.Makes.Stack + " " : "") + p.Makes.DisplayName, (worth > 0 ? Utility.getNumberWithCommas(worth) + "g" : "") + (p.Time.Length > 0 ? (worth > 0 ? ", " : "") + p.Time : ""), w);
            }
        }

        if (item is SObject gift && !gift.bigCraftable.Value)
        {
            var fans = PeoplePage.Known().Where(n => n.CanReceiveGifts() && n.getGiftTasteForThisItem(gift) == NPC.gift_taste_love).ToList();
            if (fans.Count > 0)
            {
                Head("Loved by", w);
                int cols = Math.Max(1, (w - 12) / 66);
                blocks.Add(new Block((fans.Count + cols - 1) / cols * 66 + 6, (b, x, y) =>
                {
                    for (int i = 0; i < fans.Count; i++)
                    {
                        var npc = fans[i];
                        var c = new Rectangle(x + i % cols * 66, y + i / cols * 66, 64, 64);
                        Ui.Head(b, npc, c.X, c.Y);
                        S.Hot(c, () => S.PageAs<PeoplePage>("People").Show(npc));
                    }
                }));
            }
        }

        var uses = item == null ? new() : ItemFacts.UsedIn(item);
        if (uses.Count > 0)
        {
            Head("Used in recipes you know", w);
            int cols = Math.Max(1, (w - 12) / 66);
            var icons = uses.Select(u => Entry(u.makes)).Where(u => u?.Icon != null).ToList();
            blocks.Add(new Block((icons.Count + cols - 1) / cols * 66 + 6, (b, x, y) =>
            {
                for (int i = 0; i < icons.Count; i++)
                {
                    var it = icons[i];
                    var c = new Rectangle(x + i % cols * 66, y + i / cols * 66, 60, 60);
                    Ui.SlotFrame(b, c);
                    Ui.Item(b, it.Icon, c.X + 4, c.Y + 4, 52);
                    S.Hot(c, () => { Go(it.Id); Game1.playSound("smallSelect"); }, () => S.ShowInfo(it.Icon));
                }
            }));
        }
    }
}
