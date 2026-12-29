using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using StardewValley.Menus;

namespace ValleyDuo;

/// <summary>The shipping bin: pick something, choose how many, ship it. The last thing you shipped can come back.</summary>
public sealed class BinView : BagMenuView
{
    static ItemGrabMenu Menu => Top as ItemGrabMenu;
    int pick = -1, amount;

    public override string Heading => "Shipping bin";
    public override int MarkedSlot => pick;
    public override void Opened() => pick = -1;
    public override void Key(ref HashCode h)
    {
        h.Add(pick); h.Add(amount);
        var last = Game1.getFarm().lastItemShipped;
        h.Add(last?.QualifiedItemId); h.Add(last?.Stack);
    }

    static int Worth(Item item, int n) => (int)Math.Min(int.MaxValue, (long)Utility.getSellToStorePriceOfItem(item, countStack: false) * n);

    public override void Draw(SpriteBatch b, Rectangle r)
    {
        int bottom = BackRows(b, r, "Your bag. Tap something to ship it.") - 6;
        var card = new Rectangle(r.X, r.Y, 520, bottom - r.Y);
        Ui.Card(b, card);
        if (S.BagItem(pick) is Item item)
        {
            amount = Math.Clamp(amount, 1, item.Stack);
            int slot = pick;
            Ui.SlotFrame(b, new Rectangle(card.X + 24, card.Y + 24, 96, 96));
            Ui.Item(b, item, card.X + 32, card.Y + 32, 80);
            Ui.Wrap(b, item.DisplayName, card.X + 136, card.Y + 24, card.Width - 156, 2);
            Ui.Text(b, $"{Utility.getNumberWithCommas(Worth(item, 1))} each, you have {item.Stack}", card.X + 26, card.Y + 136, Ui.Faint, Ui.Small);
            if (item.Stack > 1) Amount.Draw(S, b, new Rectangle(card.X + 14, card.Bottom - 184, card.Width - 28, 80), amount, item.Stack, n => { amount = n; S.Redraw(); });
            S.Button(b, new Rectangle(card.X + 14, card.Bottom - 98, card.Width - 28, 84), $"Ship for {Utility.getNumberWithCommas(Worth(item, amount))}", () => Ship(slot, item, amount), icon: (sb, x, y) => Ui.Cursor(sb, Ui.Coin, x + 8, y + 4));
        }
        else Ui.Wrap(b, "Tap something in your bag to ship it. You're paid overnight.", card.X + 28, card.Y + 26, card.Width - 52, 4, Ui.Faint);

        var last = new Rectangle(card.Right + 12, r.Y, r.Right - card.Right - 12, card.Height);
        Ui.Card(b, last);
        Ui.Text(b, "Last shipped", last.X + 24, last.Y + 20, Ui.Faint, Ui.Small);
        if (Game1.getFarm().lastItemShipped is not Item shipped) { Ui.Text(b, "Nothing yet", last.X + 24, last.Y + 54, Ui.Faint); return; }
        Ui.SlotFrame(b, new Rectangle(last.X + 24, last.Y + 58, 80, 80));
        Shell.DrawStack(b, shipped, new Rectangle(last.X + 32, last.Y + 66, 64, 64), 1f, 1f);
        Ui.Wrap(b, shipped.DisplayName, last.X + 118, last.Y + 58, last.Width - 134, 3, null, Ui.Small);
        S.Button(b, new Rectangle(last.X + 14, last.Bottom - 98, last.Width - 28, 84), "Take back", () => Click(Menu, Menu?.lastShippedHolder));
    }

    public override void TapSlot(int i)
    {
        if (S.BagItem(i) is not Item item) return;
        if (!Usable(item)) { S.Say($"{item.DisplayName} can't be shipped"); return; }
        pick = i; amount = item.Stack;
        Game1.playSound("smallSelect");
    }

    /// <summary>Through the farm's own shipping step, so records, animation and other mods see it.</summary>
    void Ship(int index, Item item, int n)
    {
        if (Menu == null || S.BagItem(index) != item || Menu.heldItem != null) return;
        n = Math.Clamp(n, 1, item.Stack);
        var part = item;
        if (n < item.Stack) { part = item.getOne(); part.Stack = n; item.Stack -= n; }
        Game1.getFarm().shipItem(part, Game1.player);
        Game1.playSound("Ship");
        if (S.BagItem(index) == null) pick = -1;
    }
}
