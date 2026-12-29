using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using StardewValley.Menus;

namespace ValleyDuo;

/// <summary>Every other menu that works with your bag: geodes, museum, forge, sewing, special order boxes and menus from
/// other mods built the same way. The bag is here at full size; the menu itself stays on top.</summary>
public sealed class MenuBagView : BagMenuView
{
    Item found;

    public override string Heading => TopBag switch
    {
        GeodeMenu => "Geodes", MuseumMenu => "Museum", ForgeMenu => "Forge", TailoringMenu => "Sewing", FieldOfficeMenu => "Field office", _ => "Your bag",
    };

    static string Hint => TopBag switch
    {
        GeodeMenu => "Tap a geode and Clint cracks one open for 25g.",
        MuseumMenu => "Tap something to pick it up, then choose its spot on the top screen. Faded things can't be donated.",
        ForgeMenu or TailoringMenu => "Tap something to put it in, then finish on the top screen.",
        _ => "Tap something to use it with the menu on the top screen.",
    };

    public override void Opened() => found = null;
    // The geode menu only knows the find while the crack plays; keep it to show afterwards.
    public override void Tick() { if (TopBag is GeodeMenu { geodeTreasure: Item item }) found = item; }
    public override void Key(ref HashCode h) { h.Add(TopBag?.heldItem?.QualifiedItemId); h.Add(TopBag?.heldItem?.Stack); h.Add(found?.QualifiedItemId); }

    public override void Draw(SpriteBatch b, Rectangle r)
    {
        int bottom = BackRows(b, r, "Your bag") - 6;
        var card = new Rectangle(r.X, r.Y, r.Width, bottom - r.Y);
        Ui.Card(b, card);
        float y = Ui.Wrap(b, Hint, card.X + 28, card.Y + 26, card.Width - 52, 3);
        var (item, label) = TopBag?.heldItem is Item held ? (held, "In your hand") : (found, "Last find");
        if (item == null) return;
        y = Math.Max(y + 24, card.Y + 190);
        Ui.Text(b, label, card.X + 30, y, Ui.Faint, Ui.Small);
        Ui.SlotFrame(b, new Rectangle(card.X + 28, (int)y + 34, 96, 96));
        Ui.Item(b, item, card.X + 36, y + 42, 80);
        Ui.Text(b, Ui.Fit(item.DisplayName, card.Width - 180), card.X + 142, y + 44);
        if (item.sellToStorePrice() > 0) Ui.Money(b, item.sellToStorePrice(), card.X + 142, y + 88, Ui.Faint);
        S.Hot(new Rectangle(card.X + 20, (int)y + 30, card.Width - 40, 104), () => S.ShowInfo(item));
    }

    public override void TapSlot(int i)
    {
        var menu = TopBag;
        if (menu == null) return;
        if (menu is not GeodeMenu geode)
        {
            if (menu.heldItem == null && S.BagItem(i) is Item item && !Usable(item)) { S.Say($"{item.DisplayName} doesn't work here"); return; }
            ClickSlot(menu, menu.inventory, i);
            return;
        }
        // One geode per tap: a right click picks up a single one, then it goes on the anvil.
        if (geode.geodeAnimationTimer > 0 || geode.heldItem != null || S.BagItem(i) is not Item stone) return;
        if (!Usable(stone)) { S.Say("Clint can't crack that open"); return; }
        if (Slot(geode.inventory, i) is not ClickableComponent slot) return;
        geode.receiveRightClick(slot.bounds.Center.X, slot.bounds.Center.Y);
        if (geode.heldItem != null) Click(geode, geode.geodeSpot);
        // Turned down (bag full, under 25g): put it back rather than leave it in hand.
        if (geode.heldItem != null && geode.geodeAnimationTimer <= 0)
        {
            PutAway(geode);
            S.Say(Game1.player.Money < 25 ? "Clint asks for 25g" : "Make room in your bag first");
        }
    }
}
