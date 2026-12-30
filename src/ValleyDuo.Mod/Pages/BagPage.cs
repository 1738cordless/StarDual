using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Netcode;
using StardewValley;
using StardewValley.Locations;
using StardewValley.Menus;
using StardewValley.Objects;
using StardewValley.Objects.Trinkets;

namespace ValleyDuo;

/// <summary>The rest of your bag, right above the toolbar, or all of it while the toolbar is on the top screen. Drag things between the two, onto what you're wearing, or into the trash.</summary>
public sealed class BagPage : View
{
    readonly Scroll scroll = new();

    public override bool CanDrag => true;

    public override void TapSlot(int i)
    {
        if (i < 12) { S.SelectSlot(i); return; }
        // From a back row: bring that row to the toolbar, the way the game's own swap does.
        if (S.BagItem(i) is not Item item || !S.CanAct()) return;
        for (int n = 0; n < Game1.player.MaxItems / 12 && Game1.player.Items.IndexOf(item) >= 12; n++)
            Bumpers.Allowed(() => Game1.player.shiftToolbar(true));
        S.SelectSlot(Math.Max(0, Game1.player.Items.IndexOf(item)));
    }

    public override void Key(ref HashCode h)
    {
        var p = Game1.player;
        h.Add(p.hat.Value?.QualifiedItemId); h.Add(p.shirtItem.Value?.QualifiedItemId); h.Add(p.pantsItem.Value?.QualifiedItemId); h.Add(p.boots.Value?.QualifiedItemId);
        h.Add(p.leftRing.Value?.QualifiedItemId); h.Add(p.rightRing.Value?.QualifiedItemId); h.Add(p.trashCanLevel);
        if (p.trinketItems.Count > 0) h.Add(p.trinketItems[0]?.QualifiedItemId);
    }

    public override void Draw(SpriteBatch b, Rectangle r)
    {
        int size = Math.Min(76, r.Width / 12), gridX = r.X + (r.Width - size * 12) / 2;
        int back = Math.Max(24, Game1.player.MaxItems - 12);
        int full = (back + 11) / 12 * size, shown = Math.Min(full, size * 3);
        int top = r.Y;
        // Without the toolbar down here its row comes first, a little apart, like in the game's own bag.
        if (!S.HasToolbar) top += S.BagGrid(b, gridX, top, size, 0, 12) + 8;
        // Bags made bigger by other mods scroll.
        if (full > shown)
            S.List(b, scroll, new Rectangle(gridX, top, size * 12, shown), full, off => S.BagGrid(b, gridX, top - off, size, 12, back));
        else S.BagGrid(b, gridX, top, size, 12, back);

        int y = top + shown + 14, rest = r.Bottom - y;
        DrawWorn(b, new Rectangle(r.X, y, 388, rest));
        var side = new Rectangle(r.X + 400, y, r.Width - 400, rest);
        if (S.Dragging) DrawTrash(b, side); else DrawTools(b, side);
    }

    // ---------- what you're wearing ----------

    void DrawWorn(SpriteBatch b, Rectangle r)
    {
        Ui.Card(b, r);
        var p = Game1.player;
        int slot = Math.Min(84, (r.Height - 48) / 4), top = r.Y + (r.Height - slot * 4) / 2, left = r.X + 26, right = r.Right - 26 - slot;
        // The farmer in the middle, over the same day and night backdrop as the game's inventory.
        var bg = Game1.timeOfDay >= 1900 ? Game1.nightbg : Game1.daybg;
        int px = r.Center.X - 64, py = r.Center.Y - 118;
        b.Draw(bg, new Rectangle(px, py, 128, 192), Color.White);
        FarmerRenderer.isDrawingForUI = true;
        try
        {
            p.FarmerRenderer.draw(b, new FarmerSprite.AnimationFrame(p.bathingClothes.Value ? 108 : 0, 0, false, false), p.bathingClothes.Value ? 108 : 0,
                new Rectangle(0, p.bathingClothes.Value ? 576 : 0, 16, 32), new Vector2(px + 32, py + 32), Vector2.Zero, 0.8f, 2, Color.White, 0f, 1f, p);
        }
        finally { FarmerRenderer.isDrawingForUI = false; }
        Ui.Centered(b, p.Name, new Rectangle(px - 16, py + 194, 160, 40), Ui.Ink, Ui.Small);

        Worn(b, new Rectangle(left, top, slot, slot), p.hat.Value, 42, "hat", i => i is Hat, i => Swap(p.hat, i as Hat));
        Worn(b, new Rectangle(left, top + slot, slot, slot), p.shirtItem.Value, 69, "shirt", i => i is Clothing { clothesType.Value: Clothing.ClothesType.SHIRT }, i => Swap(p.shirtItem, i as Clothing));
        Worn(b, new Rectangle(left, top + slot * 2, slot, slot), p.pantsItem.Value, 68, "pants", i => i is Clothing { clothesType.Value: Clothing.ClothesType.PANTS }, i => Swap(p.pantsItem, i as Clothing));
        Worn(b, new Rectangle(left, top + slot * 3, slot, slot), p.boots.Value, 40, "boots", i => i is Boots, i => Swap(p.boots, i as Boots));
        Worn(b, new Rectangle(right, top, slot, slot), p.leftRing.Value, 41, "ring", i => i is Ring, i => Swap(p.leftRing, i as Ring));
        Worn(b, new Rectangle(right, top + slot, slot, slot), p.rightRing.Value, 41, "ring", i => i is Ring, i => Swap(p.rightRing, i as Ring));
        if (p.stats.Get("trinketSlots") != 0)
            Worn(b, new Rectangle(right, top + slot * 2, slot, slot), p.trinketItems.Count > 0 ? p.trinketItems[0] : null, 70, "trinket", i => i is Trinket, i =>
            {
                while (p.trinketItems.Count == 0) p.trinketItems.Add(null);
                var old = p.trinketItems[0];
                p.trinketItems[0] = i as Trinket;
                return old;
            });
    }

    static Item Swap<T>(NetRef<T> slot, T item) where T : Item => Utility.PerformSpecialItemGrabReplacement(Game1.player.Equip(item, slot));

    void Worn(SpriteBatch b, Rectangle r, Item item, int emptyTile, string what, Func<Item, bool> fits, Func<Item, Item> equip)
    {
        var dragged = S.BagItem(S.DragSlot);
        var placed = dragged == null ? null : Utility.PerformSpecialItemPlaceReplacement(dragged);
        bool ok = placed != null && fits(placed);
        b.Draw(Game1.menuTexture, r, Game1.getSourceRectForStandardTileSheet(Game1.menuTexture, item != null ? 10 : emptyTile), Color.White * (dragged != null && !ok ? 0.5f : 1f));
        if (item != null) S.Scaled(b, r.Width / 64f, () => Shell.DrawStack(b, item, new Rectangle((int)(r.X * 64f / r.Width), (int)(r.Y * 64f / r.Width), 64, 64), 0.9f, 1f));
        if (ok) Ui.Frame(b, r, Ui.Good);
        S.Hot(r, () =>
        {
            if (item == null) { S.Say($"Drag a {what} here to wear it"); return; }
            if (!S.CanAct()) return;
            if (!Game1.player.couldInventoryAcceptThisItem(item)) { S.Say("Your bag is full"); return; }
            var off = equip(null);
            if (off != null) Game1.player.addItemToInventory(off);
            Game1.playSound("dwop");
        }, item != null ? () => S.ShowInfo(item) : null);
        S.DropZone(r, from =>
        {
            if (S.BagItem(from) is not Item moving || !S.CanAct()) return;
            var wear = Utility.PerformSpecialItemPlaceReplacement(moving);
            if (!fits(wear)) { S.Say($"That's not a {what}"); return; }
            bool hands = from == Game1.player.CurrentToolIndex;
            if (hands) moving.actionWhenStopBeingHeld(Game1.player);
            Game1.player.Items[from] = null;
            Game1.player.Items[from] = equip(wear);
            if (hands) Shell.RefreshHands();
            Game1.playSound(what == "ring" ? "crit" : what == "hat" ? "grassyStep" : what == "trinket" ? "clank" : "sandyStep");
        });
    }

    // ---------- buttons and trash ----------

    Item chest;

    void DrawTools(SpriteBatch b, Rectangle r)
    {
        int h = Math.Min(92, (r.Height - 12) / 3);
        S.Button(b, new Rectangle(r.X, r.Y, r.Width, h), "Stack to chests", QuickStack, icon: (sb, x, y) => Ui.Item(sb, chest ??= ItemRegistry.Create("(BC)130"), x - 4, y - 2, 52));
        S.Button(b, new Rectangle(r.X, r.Y + h + 6, r.Width, h), "Sort bag", () =>
        {
            if (!S.CanAct()) return;
            Game1.player.CurrentItem?.actionWhenStopBeingHeld(Game1.player);
            ItemGrabMenu.organizeItemsInList(Game1.player.Items);
            Shell.RefreshHands();
            Game1.playSound("Ship");
        }, icon: (sb, x, y) => Ui.Cursor(sb, new Rectangle(162, 440, 16, 16), x - 4, y - 2, 3));
        var c = new Rectangle(r.X, r.Y + h * 2 + 12, r.Width, r.Bottom - (r.Y + h * 2 + 12));
        if (c.Height > 110) DrawHeld(b, c);
    }

    /// <summary>What's in your hands: what it is, what it's worth and which bundles want it.</summary>
    void DrawHeld(SpriteBatch b, Rectangle c)
    {
        Ui.Card(b, c);
        var item = Game1.player.CurrentItem;
        if (item == null) { Ui.Wrap(b, "Drag things to move, wear or trash them. Hold one to see what it does.", c.X + 28, c.Y + 26, c.Width - 52, 5, Ui.Faint); return; }
        string key = item.QualifiedItemId + item.Quality;
        if (key != heldKey) { heldKey = key; bundles = item is StardewValley.Object o ? BundleData.Needing(o) : new(); }
        string todo = null;
        if (ItemRegistry.GetData(item.QualifiedItemId) is { } data)
            todo = item is StardewValley.Object && StardewValley.Locations.LibraryMuseum.IsItemSuitableForDonation(item.QualifiedItemId) ? "The museum doesn't have this yet" : ItemFacts.NotShipped(data) ? "Never shipped yet" : null;
        Ui.SlotFrame(b, new Rectangle(c.X + 26, c.Y + 26, 80, 80));
        Ui.Item(b, item, c.X + 34, c.Y + 34);
        int x = c.X + 122, w = c.Right - 26 - x, price = item.sellToStorePrice();
        Ui.Name(b, item.DisplayName, x, c.Y + 46, w);
        if (item is Tool || price <= 0) Ui.Text(b, Ui.Fit(item.getCategoryName(), w, Ui.Small), x, c.Y + 76, Ui.Faint, Ui.Small);
        else
        {
            Ui.Cursor(b, Ui.Coin, x, c.Y + 74, 3);
            Ui.Text(b, Utility.getNumberWithCommas(price) + (item.Stack > 1 ? $" each, {Utility.getNumberWithCommas(price * item.Stack)} for all" : ""), x + 34, c.Y + 76, Ui.Faint, Ui.Small);
        }
        int y = c.Y + 118, bottom = c.Bottom - 22;
        if (bundles.Count > 0 && bottom - y > 56) { Ui.Text(b, Ui.Fit("For " + string.Join(", ", bundles), c.Width - 56, Ui.Small), c.X + 28, bottom - 28, Ui.Good, Ui.Small); bottom -= 32; }
        if (todo != null && bottom - y > 56) { Ui.Text(b, Ui.Fit(todo, c.Width - 56, Ui.Small), c.X + 28, bottom - 28, Ui.Bad, Ui.Small); bottom -= 32; }
        string about = "";
        try { about = item.getDescription().Replace("\r", "").Replace('\n', ' '); } catch (Exception) { }
        if (bottom - y >= Ui.Small.LineSpacing) Ui.Wrap(b, about, c.X + 28, y, c.Width - 56, (bottom - y) / Ui.Small.LineSpacing, null, Ui.Small);
        S.Hot(c, () => S.ShowInfo(item));
    }

    string heldKey;
    List<string> bundles = new();

    void DrawTrash(SpriteBatch b, Rectangle r)
    {
        bool over = r.Contains(S.DragAt);
        Ui.Card(b, r, over ? new Color(255, 190, 180) : Color.White);
        int lvl = Game1.player.trashCanLevel * 18, x = r.Center.X - 54, y = r.Center.Y - 96;
        Ui.Cursor(b, new Rectangle(564 + lvl, 102, 18, 26), x, y, 6);
        b.Draw(Game1.mouseCursors, new Vector2(x + 90, y + 60), new Rectangle(564 + lvl, 129, 18, 10), Color.White, over ? -0.8f : 0f, new Vector2(16, 10), 6f, SpriteEffects.None, 0f);
        Ui.Centered(b, over ? "Let go to trash" : "Trash", new Rectangle(r.X, y + 160, r.Width, 48));
        S.DropZone(r, from =>
        {
            if (S.BagItem(from) is not Item item || !S.CanAct()) return;
            if (!item.canBeTrashed()) { S.Say($"You can't throw away {item.DisplayName}"); return; }
            bool hands = from == Game1.player.CurrentToolIndex;
            if (hands) item.actionWhenStopBeingHeld(Game1.player);
            Game1.player.Items[from] = null;
            // The game's own trash: its sound, and the refund from a better trash can.
            Utility.trashItem(item);
            if (hands) Shell.RefreshHands();
        });
    }

    /// <summary>Tops up stacks that already exist in chests in this place. Never tools or what you're holding.</summary>
    void QuickStack()
    {
        if (!S.CanAct()) return;
        var loc = Game1.currentLocation;
        var chests = loc.objects.Values.OfType<Chest>().Where(c => c.playerChest.Value && c.SpecialChestType is not (Chest.SpecialChestTypes.MiniShippingBin or Chest.SpecialChestTypes.AutoLoader)).ToList();
        if (loc is FarmHouse house && house.fridge.Value != null && house.fridgePosition != Point.Zero) chests.Add(house.fridge.Value);
        if (loc is IslandFarmHouse island && island.fridge.Value != null) chests.Add(island.fridge.Value);
        // A chest another player has open is left alone.
        chests.RemoveAll(c => c.GetMutex().IsLocked() && !c.GetMutex().IsLockHeld());
        if (chests.Count == 0) { S.Say("No chests here"); return; }
        var items = Game1.player.Items;
        int moved = 0;
        for (int i = 0; i < items.Count; i++)
        {
            if (items[i] is not Item item || i == Game1.player.CurrentToolIndex || item is Tool) continue;
            foreach (var c in chests)
            {
                if (!c.GetItemsForPlayer().Any(o => o != null && o.canStackWith(item))) continue;
                int before = item.Stack;
                var left = c.addItem(item);
                moved += before - (left?.Stack ?? 0);
                items[i] = left;
                if (left == null) break;
                item = left;
            }
        }
        if (moved > 0) Game1.playSound("Ship");
        S.Say(moved > 0 ? $"Stored {moved} item{(moved == 1 ? "" : "s")}" : "Nothing matches what's in the chests here");
    }
}
