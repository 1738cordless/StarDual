using System;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using StardewValley.Menus;

namespace ValleyDuo;

/// <summary>A Community Center room: pick a bundle, then tap what to give.</summary>
public sealed class BundleView : BagMenuView
{
    static JunimoNoteMenu Note => Top as JunimoNoteMenu;
    static bool Readable => Game1.player.hasOrWillReceiveMail("canReadJunimoText");
    /// <summary>Opened from the game menu, a room can only be looked at.</summary>
    static bool LookOnly => Note?.fromGameMenu == true;

    public override string Heading => !Readable ? "???" : Note is { specificBundlePage: true, currentPageBundle: { } open } ? open.label : "Bundles";

    public override void Key(ref HashCode h)
    {
        var n = Note;
        if (n == null) return;
        h.Add(n.specificBundlePage); h.Add(n.currentPageBundle?.label); h.Add(n.whichArea); h.Add(n.heldItem?.QualifiedItemId);
        foreach (var x in n.bundles) h.Add(x.complete);
        foreach (var x in n.ingredientSlots) h.Add(x.item?.QualifiedItemId);
        if (n.currentPageBundle != null) foreach (var x in n.currentPageBundle.ingredients) h.Add(x.completed);
    }

    public override void Draw(SpriteBatch b, Rectangle r)
    {
        var note = Note;
        if (note == null) return;
        if (!Readable) { Ui.Wrap(b, "The writing is like nothing you've ever seen.", r.X + 14, r.Y + 14, r.Width - 28, 3, Ui.Faint); return; }
        if (!note.specificBundlePage) { DrawRoom(b, r, note); return; }

        int bottom = BackRows(b, r, LookOnly ? "Visit the Community Center to give things." : "Your bag. Tap something to give it.") - 6;
        var page = note.currentPageBundle;
        var card = new Rectangle(r.X, r.Y, r.Width, bottom - r.Y);
        Ui.Card(b, card);
        int filled = note.ingredientSlots.Count(c => c.item != null), slots = page.numberOfIngredientSlots;
        int cols = Math.Min(9, (card.Width - 48) / 92);
        for (int i = 0; i < Math.Min(note.ingredientList.Count, cols * 2); i++)
        {
            var item = note.ingredientList[i].item;
            var c = new Rectangle(card.X + 26 + i % cols * 92, card.Y + 26 + i / cols * 92, 84, 84);
            bool done = i < page.ingredients.Count && page.ingredients[i].completed;
            Ui.SlotFrame(b, c);
            if (item != null)
            {
                Shell.DrawStack(b, item, new Rectangle(c.X + 10, c.Y + 10, 64, 64), 1f, done ? 0.35f : 1f);
                S.Hot(c, () => S.ShowInfo(item));
            }
            if (done) Ui.Cursor(b, Ui.CheckOn, c.Right - 40, c.Bottom - 40);
        }
        var back = new Rectangle(card.X + 14, card.Bottom - 96, 230, 82);
        S.Button(b, back, "Back", () => { if (Note?.heldItem == null) Click(Note, Note?.backButton); }, icon: (sb, x, y) => Ui.Cursor(sb, Ui.ArrowLeft, x, y + 2));
        if (note.purchaseButton != null)
            S.Button(b, new Rectangle(card.Right - 440, card.Bottom - 96, 426, 82), $"Pay {Utility.getNumberWithCommas(page.ingredients.LastOrDefault().stack)}", () => Click(Note, Note?.purchaseButton),
                Game1.player.Money >= page.ingredients.LastOrDefault().stack && !LookOnly, (sb, x, y) => Ui.Cursor(sb, Ui.Coin, x + 8, y + 4));
        else Ui.Right(b, $"{filled} of {slots} given", card.Right - 28, card.Bottom - 74, filled == slots ? Ui.Good : Ui.Faint);
    }

    void DrawRoom(SpriteBatch b, Rectangle r, JunimoNoteMenu note)
    {
        int n = note.bundles.Count, cols = 2, w = (r.Width - 12) / cols, h = Math.Min(124, (r.Height - 96) / Math.Max(1, (n + 1) / 2));
        for (int i = 0; i < n; i++)
        {
            var bundle = note.bundles[i];
            var c = new Rectangle(r.X + i % cols * (w + 12), r.Y + i / cols * h, w, h - 10);
            Ui.Card(b, c, bundle.complete ? Ui.Off : Color.White);
            if (bundle.complete) Ui.Cursor(b, Ui.CheckOn, c.X + 26, c.Center.Y - 18);
            else if (bundle.sprite?.Texture != null) { var src = bundle.sprite.sourceRect; float z = src.Height > 20 ? 2 : 3; Ui.Icon(b, bundle.sprite.Texture, src, c.X + 56 - src.Width * z / 2, c.Center.Y - src.Height * z / 2, z); }
            Ui.Text(b, Ui.Fit(bundle.label, w - 126), c.X + 98, c.Center.Y - 20, bundle.complete ? Ui.Faint : Ui.Ink);
            S.Hot(c, () => { if (Note == note && JunimoNoteMenu.canClick && !bundle.complete) Click(note, bundle); });
        }
        if (LookOnly && note.areaNextButton != null && note.areaNextButton.visible)
        {
            S.Button(b, new Rectangle(r.X, r.Bottom - 84, 260, 80), "Room", () => { if (Note != null) Click(Note, Note.areaBackButton); }, icon: (sb, x, y) => Ui.Cursor(sb, Ui.ArrowLeft, x, y + 2));
            S.Button(b, new Rectangle(r.Right - 260, r.Bottom - 84, 260, 80), "Room", () => { if (Note != null) Click(Note, Note.areaNextButton); }, icon: (sb, x, y) => Ui.Cursor(sb, Ui.ArrowRight, x, y + 2));
        }
    }

    public override float SlotAlpha(Item item) => Note?.specificBundlePage == true ? base.SlotAlpha(item) : 1f;

    public override void TapSlot(int i)
    {
        var note = Note;
        if (note == null || !note.specificBundlePage || !JunimoNoteMenu.canClick || note.heldItem != null || S.BagItem(i) is not Item item) return;
        if (LookOnly) { S.Say("Visit the Community Center to give things"); return; }
        if (!Usable(item)) { S.Say("This bundle doesn't need that"); return; }
        // The same two clicks as on top: pick it up, then drop it on the first empty slot that takes it.
        ClickSlot(note, note.inventory, i);
        if (note.heldItem == null) return;
        var slot = note.ingredientSlots.FirstOrDefault(c => c.item == null && note.currentPageBundle.canAcceptThisItem(note.heldItem, c));
        if (slot != null) Click(note, slot); else S.Say("This bundle doesn't need that");
        if (note.heldItem != null && Game1.player.addItemToInventoryBool(note.heldItem)) note.heldItem = null;
    }
}
