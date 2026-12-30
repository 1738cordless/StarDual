using System;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using StardewValley.Menus;

namespace ValleyDuo;

/// <summary>Shared by the touch versions of menus with your bag in them. Taps click the matching slot in the game's own
/// menu wherever possible, so its rules (and other mods' changes to them) decide what happens.</summary>
public abstract class BagMenuView : View
{
    protected static IClickableMenu Top => Game1.activeClickableMenu;
    protected static MenuWithInventory TopBag => Top as MenuWithInventory;
    readonly Scroll back = new();

    public override int MarkedSlot => -1;
    public override float SlotAlpha(Item item) => Usable(item) ? 1f : 0.35f;

    protected static bool Usable(Item item)
    {
        var bag = TopBag?.inventory ?? (Top as ShopMenu)?.inventory ?? (Top as JunimoNoteMenu)?.inventory;
        try { return bag?.highlightMethod?.Invoke(item) ?? true; } catch (Exception) { return true; }
    }

    protected static void Click(IClickableMenu menu, ClickableComponent c)
    {
        if (menu != null && c != null) menu.receiveLeftClick(c.bounds.Center.X, c.bounds.Center.Y);
    }

    protected static ClickableComponent Slot(InventoryMenu grid, int index) => grid?.inventory?.FirstOrDefault(c => int.TryParse(c.name, out int n) && n == index);

    protected static void ClickSlot(IClickableMenu menu, InventoryMenu grid, int index) => Click(menu, Slot(grid, index));

    /// <summary>The bag's back rows at the bottom of the panel, right above the toolbar. While the toolbar is on
    /// the top screen its row is here too, so everything you carry can still be tapped. Returns where they start.</summary>
    protected int BackRows(SpriteBatch b, Rectangle r, string label)
    {
        int size = Math.Min(72, r.Width / 12), more = Math.Max(0, Game1.player.MaxItems - 12);
        int x = r.X + (r.Width - size * 12) / 2, full = (more + 11) / 12 * size, shown = Math.Min(full, size * 2), top = r.Bottom - shown, y = top;
        if (!S.HasToolbar)
        {
            y -= size + (more > 0 ? 8 : 0);
            S.BagGrid(b, x, y, size, 0, 12);
        }
        if (more > 0)
        {
            if (full > shown) S.List(b, back, new Rectangle(x, top, size * 12, shown), full, off => S.BagGrid(b, x, top - off, size, 12, more));
            else S.BagGrid(b, x, top, size, 12, more);
        }
        Ui.Text(b, Ui.Fit(label, r.Width - 8, Ui.Small), x + 4, y - 32, Ui.Faint, Ui.Small);
        return y - 36;
    }

    /// <summary>Hands back anything the menu is still holding for you.</summary>
    protected static void PutAway(MenuWithInventory menu)
    {
        if (menu?.heldItem != null && Game1.player.addItemToInventoryBool(menu.heldItem)) menu.heldItem = null;
    }
}
