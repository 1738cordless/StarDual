using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using StardewValley.Menus;

namespace ValleyDuo;

/// <summary>The shipping bin: pick something here or on the top screen, choose how many, ship it. The amount and the
/// Ship button are here from the moment the bin opens. The last thing you shipped can come back.</summary>
public sealed class BinView : BagMenuView
{
    /// <summary>A second press this soon is the same press seen twice, not a wish to ship.</summary>
    const int AgainTicks = 15;

    static ItemGrabMenu Menu => Top as ItemGrabMenu;
    // The item itself, not its slot, so whatever moves into that slot later is never shipped by mistake.
    Item pick;
    int amount, pickedAt;
    /// <summary>Picked by you, not just the item you came with.</summary>
    bool chosen;

    int Index => pick == null ? -1 : Game1.player.Items.IndexOf(pick);

    public override string Heading => "Shipping bin";
    public override int MarkedSlot => Index;

    /// <summary>Starts with what you're holding, if the bin takes it.</summary>
    public override void Opened()
    {
        Unpick();
        if (Game1.player.ActiveItem is Item held && Usable(held)) { pick = held; amount = held.Stack; }
    }

    void Unpick() { pick = null; amount = 0; chosen = false; }

    public override void Key(ref HashCode h)
    {
        h.Add(Index); h.Add(amount);
        var last = Game1.getFarm().lastItemShipped;
        h.Add(last?.QualifiedItemId); h.Add(last?.Stack); h.Add(last?.Quality);
    }

    static int Worth(Item item, int n) => (int)Math.Min(int.MaxValue, (long)Utility.getSellToStorePriceOfItem(item, countStack: false) * n);

    public override void Draw(SpriteBatch b, Rectangle r)
    {
        int bottom = BackRows(b, r, "Your bag. Tap something to ship it.") - 6;
        var card = new Rectangle(r.X, r.Y, 520, bottom - r.Y);
        Ui.Card(b, card);
        var amounts = new Rectangle(card.X + 14, card.Bottom - 184, card.Width - 28, 80);
        var ship = new Rectangle(card.X + 14, card.Bottom - 98, card.Width - 28, 84);
        Ui.SlotFrame(b, new Rectangle(card.X + 24, card.Y + 24, 96, 96));
        if (Index >= 0)
        {
            var item = pick;
            amount = Math.Clamp(amount, 1, Math.Max(1, item.Stack));
            Ui.Item(b, item, card.X + 32, card.Y + 32, 80);
            Ui.Wrap(b, item.DisplayName, card.X + 136, card.Y + 24, card.Width - 156, 2);
            Ui.Text(b, $"{Utility.getNumberWithCommas(Worth(item, 1))} each, you have {item.Stack}", card.X + 26, card.Y + 136, Ui.Faint, Ui.Small);
            Amount.Draw(S, b, amounts, amount, item.Stack, n => { if (pick == item) amount = n; S.Redraw(); });
            S.Button(b, ship, $"Ship for {Utility.getNumberWithCommas(Worth(item, amount))}", () => { if (pick == item) Ship(); }, icon: (sb, x, y) => Ui.Cursor(sb, Ui.Coin, x + 8, y + 4));
        }
        else
        {
            Ui.Wrap(b, "Pick something from your bag. You're paid overnight.", card.X + 136, card.Y + 24, card.Width - 156, 4, Ui.Faint, Ui.Small);
            void Hint() => S.Say("Pick something from your bag first");
            Amount.Draw(S, b, amounts, 0, 0, null, Hint);
            S.Button(b, ship, "Ship", Hint, enabled: false);
        }

        var last = new Rectangle(card.Right + 12, r.Y, r.Right - card.Right - 12, card.Height);
        Ui.Card(b, last);
        Ui.Text(b, "Last shipped", last.X + 24, last.Y + 20, Ui.Faint, Ui.Small);
        if (Game1.getFarm().lastItemShipped is not Item shipped) { Ui.Text(b, "Nothing yet", last.X + 24, last.Y + 54, Ui.Faint); return; }
        Ui.SlotFrame(b, new Rectangle(last.X + 24, last.Y + 58, 80, 80));
        Shell.DrawStack(b, shipped, new Rectangle(last.X + 32, last.Y + 66, 64, 64), 1f, 1f);
        Ui.Wrap(b, shipped.DisplayName, last.X + 118, last.Y + 58, last.Width - 134, 3, null, Ui.Small);
        S.Button(b, new Rectangle(last.X + 14, last.Bottom - 98, last.Width - 28, 84), "Take back", TakeBack);
    }

    public override void TapSlot(int i)
    {
        if (S.BagItem(i) is not Item item) return;
        if (!Usable(item)) { S.Say($"{item.DisplayName} can't be shipped"); return; }
        Pick(item);
    }

    void Pick(Item item)
    {
        pick = item; amount = item.Stack; chosen = true; pickedAt = Game1.ticks;
        Game1.playSound("smallSelect");
        S.Redraw();
    }

    /// <summary>A press on a bag slot on the top screen: the first one picks the item, another one ships the amount
    /// shown here, so a controller never needs the touch screen. Returns false if the press isn't for the bin.</summary>
    public bool PressOnTop(Item item)
    {
        if (!Usable(item)) return false;
        if (pick != item || !chosen) Pick(item);
        else if (Game1.ticks - pickedAt >= AgainTicks) Ship();
        return true;
    }

    /// <summary>Through the bin's own shipping step, so records, animation, sound and other mods see it.</summary>
    void Ship()
    {
        if (Menu is not { heldItem: null } menu || Index < 0) return;
        var item = pick;
        int n = Math.Clamp(amount, 1, Math.Max(1, item.Stack));
        void Send(Item what)
        {
            if (menu.behaviorFunction != null) menu.behaviorFunction(what, Game1.player);
            else Game1.getFarm().shipItem(what, Game1.player);
        }
        if (n >= item.Stack) { Send(item); Unpick(); }
        else
        {
            var part = item.getOne();
            part.Stack = n;
            Send(part);
            item.Stack -= n;
            // What's left stays picked, ready for the next amount.
            amount = item.Stack; pickedAt = Game1.ticks;
        }
        S.Redraw();
    }

    void TakeBack()
    {
        var shipped = Game1.getFarm().lastItemShipped;
        if (shipped == null || Menu is not { heldItem: null } menu) return;
        Click(menu, menu.lastShippedHolder);
        if (Game1.getFarm().lastItemShipped == shipped) S.Say("Your bag is full");
    }
}
