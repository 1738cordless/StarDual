using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using StardewValley.Menus;
using StardewValley.Objects;

namespace ValleyDuo;

/// <summary>An open chest, fridge, treasure or anything else that's a box of items next to your bag.</summary>
public sealed class ChestView : BagMenuView
{
    static ItemGrabMenu Menu => Top as ItemGrabMenu;
    static bool Storage => Menu?.source is ItemGrabMenu.source_chest || Menu?.context is Chest || Menu?.sourceItem is Chest;
    readonly Scroll scroll = new();

    public override string Heading => Menu?.source switch
    {
        ItemGrabMenu.source_overflow => "Bag full",
        ItemGrabMenu.source_fishingChest => "Treasure",
        ItemGrabMenu.source_gift => "Gift",
        _ => Chest() is Chest { fridge.Value: true } ? "Fridge" : (Chest() as Item ?? Menu?.sourceItem)?.DisplayName ?? "Storage",
    };

    static Chest Chest() => Menu?.context as Chest ?? Menu?.sourceItem as Chest;

    public override void Opened() => scroll.Y = 0;
    public override bool CanDrag => true;
    public override bool CanArrange() => Menu?.heldItem == null;

    public override void Key(ref HashCode h)
    {
        var items = Menu?.ItemsToGrabMenu?.actualInventory;
        if (items == null) return;
        for (int i = 0; i < items.Count; i++) if (items[i] is Item it) { h.Add(i); h.Add(it.QualifiedItemId); h.Add(it.Stack); h.Add(it.Quality); }
        h.Add(Menu.heldItem?.QualifiedItemId);
    }

    public override void Draw(SpriteBatch b, Rectangle r)
    {
        if (Menu?.ItemsToGrabMenu is not InventoryMenu store) return;
        var items = store.actualInventory;
        int top = BackRows(b, r, Storage ? "Tap to store. Hold for an amount, drag to arrange." : "Your bag. Drag something to the trash to make room.");

        const int buttonH = 80;
        var grid = new Rectangle(r.X, r.Y, r.Width, top - buttonH - 16 - r.Y);
        int size = Math.Min(75, r.Width / 12), count = Math.Max(items.Count, store.capacity), x0 = r.X + (r.Width - size * 12) / 2;
        S.List(b, scroll, new Rectangle(x0, grid.Y, size * 12, grid.Height / size * size), (count + 11) / 12 * size, off =>
        {
            float k = size / 64f;
            S.Scaled(b, k, () =>
            {
                Rectangle Cell(int i) => new((int)(x0 / k) + i % 12 * 64, (int)((grid.Y - off) / k) + i / 12 * 64, 64, 64);
                for (int i = 0; i < count; i++) Ui.SlotFrame(b, Cell(i));
                for (int i = 0; i < count; i++)
                {
                    int n = i;
                    var c = Cell(i);
                    if (c.Bottom * k < grid.Y || c.Y * k > grid.Bottom) continue;
                    var item = i < items.Count ? items[i] : null;
                    if (item == null) continue;
                    Shell.DrawStack(b, item, c, 0.85f, 1f);
                    S.Hot(c, () => Take(n), () => TakeSome(n), glow: false);
                }
            });
        });
        if (S.Dragging && Storage) S.DropZone(grid, from => TapSlot(from));

        var row = new Rectangle(r.X, top - buttonH - 4, r.Width, buttonH);
        int w = (row.Width - 12) / 3;
        if (S.Dragging || !Storage)
        {
            var bin = new Rectangle(row.X, row.Y, S.Dragging ? row.Width : w, row.Height);
            S.Button(b, bin, S.Dragging && bin.Contains(S.DragAt) ? "Let go to trash" : "Trash", () => S.Say("Drag something from your bag here"),
                icon: (sb, x, y) => Ui.Cursor(sb, new Rectangle(564 + Game1.player.trashCanLevel * 18, 102, 18, 26), x, y - 4, 2), on: S.Dragging && bin.Contains(S.DragAt));
            S.DropZone(bin, Trash);
            if (!S.Dragging && !Storage) S.Button(b, new Rectangle(row.X + w + 6, row.Y, w * 2 + 6, row.Height), "Take all", TakeAll);
            return;
        }
        S.Button(b, new Rectangle(row.X, row.Y, w, row.Height), "Fill stacks", () => { Menu?.FillOutStacks(); Game1.playSound("Ship"); }, icon: (sb, x, y) => Ui.Cursor(sb, new Rectangle(103, 469, 16, 16), x, y, 3));
        S.Button(b, new Rectangle(row.X + w + 6, row.Y, w, row.Height), "Sort", () => { if (Menu?.ItemsToGrabMenu is InventoryMenu s) { ItemGrabMenu.organizeItemsInList(s.actualInventory); Game1.playSound("Ship"); } },
            icon: (sb, x, y) => Ui.Cursor(sb, new Rectangle(162, 440, 16, 16), x, y, 3));
        S.Button(b, new Rectangle(row.X + (w + 6) * 2, row.Y, w, row.Height), "Take all", TakeAll);
    }

    void Take(int i)
    {
        var menu = Menu;
        if (menu?.heldItem != null) PutAway(menu);
        if (menu?.heldItem != null) return;
        var item = i < menu.ItemsToGrabMenu.actualInventory.Count ? menu.ItemsToGrabMenu.actualInventory[i] : null;
        if (item == null) return;
        if (!Game1.player.couldInventoryAcceptThisItem(item.getOne()) && !item.IsRecipe) { S.Say("Your bag is full"); return; }
        ClickSlot(menu, menu.ItemsToGrabMenu, i);
        PutAway(menu);
        PutBack(i);
    }

    /// <summary>When only part of a stack fitted in the bag, the rest goes back where it came from instead of staying in
    /// the hand on the top screen.</summary>
    void PutBack(int i)
    {
        if (Menu is not { heldItem: Item rest, ItemsToGrabMenu.actualInventory: { } items } menu || i >= items.Count || items[i] != null) return;
        items[i] = rest;
        menu.heldItem = null;
        S.Say("Your bag is full");
    }

    void TakeAll()
    {
        // Slots can close up as they empty, so look again after each one instead of trusting positions.
        for (int guard = 0; guard < 200 && Menu?.ItemsToGrabMenu is InventoryMenu store; guard++)
        {
            int next = -1;
            for (int i = 0; i < store.actualInventory.Count && next < 0; i++)
                if (store.actualInventory[i] is Item it && Slot(store, i) != null && Game1.player.couldInventoryAcceptThisItem(it)) next = i;
            if (next < 0) break;
            var (item, stack) = (store.actualInventory[next], store.actualInventory[next].Stack);
            ClickSlot(Menu, store, next);
            PutAway(Menu);
            PutBack(next);
            if (Menu?.ItemsToGrabMenu is InventoryMenu s && next < s.actualInventory.Count && s.actualInventory[next] == item && item.Stack == stack) break;
        }
        if (Menu?.ItemsToGrabMenu is InventoryMenu left)
            foreach (var item in left.actualInventory) if (item != null) { S.Say("Your bag is full"); break; }
    }

    public override void TapSlot(int i)
    {
        if (S.BagItem(i) is not Item item) return;
        if (!Storage && Menu?.behaviorFunction == null) { S.ShowInfo(item); return; }
        if (Menu?.heldItem != null) PutAway(Menu);
        if (Menu?.heldItem != null) return;
        int before = item.Stack;
        ClickSlot(Menu, Menu.inventory, i);
        PutAway(Menu);
        if (S.BagItem(i) == item && item.Stack == before && Usable(item)) S.Say("There's no room in there");
    }

    public override void HoldSlot(int i)
    {
        if (S.BagItem(i) is not Item item) return;
        if (item.Stack <= 1 || Chest() is not Chest chest || Menu?.context is not StardewValley.Objects.Chest && Menu?.sourceItem is not StardewValley.Objects.Chest) { S.ShowInfo(item); return; }
        // Tapping goes through the game's menu, which checks this itself.
        if (!Usable(item)) { S.Say($"{item.DisplayName} can't go in there"); return; }
        S.AskNumber("Store how many?", Math.Max(1, item.Stack / 2), item.Stack, n =>
        {
            if (Chest() != chest || S.BagItem(i) != item || n > item.Stack) return;
            var part = item.getOne();
            part.Stack = n;
            int moved = n - (chest.addItem(part)?.Stack ?? 0);
            if (moved == 0) { S.Say("There's no room in there"); return; }
            item.Stack -= moved;
            if (item.Stack <= 0) Game1.player.Items[i] = null;
            Game1.playSound("Ship");
        });
    }

    void TakeSome(int i)
    {
        var items = Menu?.ItemsToGrabMenu?.actualInventory;
        if (items == null || i >= items.Count || items[i] is not Item item) return;
        if (item.Stack <= 1 || Chest() is not Chest chest) { S.ShowInfo(item); return; }
        S.AskNumber("Take how many?", Math.Max(1, item.Stack / 2), item.Stack, n =>
        {
            if (Chest() != chest || i >= items.Count || items[i] != item || n > item.Stack) return;
            var part = item.getOne();
            part.Stack = n;
            int moved = n - (Game1.player.addItemToInventory(part)?.Stack ?? 0);
            if (moved == 0) { S.Say("Your bag is full"); return; }
            item.Stack -= moved;
            if (item.Stack <= 0) items[i] = null;
            Game1.playSound("Ship");
        });
    }

    void Trash(int from)
    {
        if (S.BagItem(from) is not Item item || Menu?.heldItem != null) return;
        if (!item.canBeTrashed()) { S.Say($"You can't throw away {item.DisplayName}"); return; }
        Game1.player.Items[from] = null;
        Utility.trashItem(item);
    }
}
