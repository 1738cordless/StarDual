using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using StardewValley.BellsAndWhistles;
using StardewValley.Menus;

namespace ValleyDuo;

/// <summary>Any question the game asks: the question, and its answers as rows you can tap.</summary>
public sealed class ChoicesView : View
{
    static DialogueBox Box => Game1.activeClickableMenu as DialogueBox;
    readonly Scroll scroll = new();

    public override bool Full => true;
    public override void Opened() => scroll.Y = 0;
    public override void Key(ref HashCode h) { h.Add(Box?.selectedResponse); h.Add(Box?.getCurrentString()); h.Add(Box?.responses?.Length); }

    public override void Draw(SpriteBatch b, Rectangle r)
    {
        S.DrawBackdrop(b);
        var d = Box;
        if (d?.responses is not { Length: > 0 } answers) return;
        int w = Math.Min(r.Width - 140, 1120), x = (r.Width - w) / 2, inner = w - 48, max = r.Height - 130;
        string ask = d.getCurrentString() ?? "";
        int askH = ask.Length > 0 ? SpriteText.getHeightOfString(ask, inner) + 36 : 0;
        var heights = new int[answers.Length];
        int total = 0;
        for (int i = 0; i < answers.Length; i++) total += heights[i] = Math.Max(92, SpriteText.getHeightOfString(answers[i].responseText, inner - 24) + 44);
        // The question gives way first if everything doesn't fit; answers scroll as a last resort.
        if (askH + total > max && askH > max / 3) askH = 0;
        int list = Math.Min(total, max - askH), h = askH + list + 16, y = (r.Height - h) / 2 + 8;
        Frame(b, new Rectangle(x, y, w, h));
        if (askH > 0) SpriteText.drawString(b, ask, x + 24, y + 16, 999999, inner, color: Theme.Quill);
        var view = new Rectangle(x + 8, y + askH + 8, w - 16, list);
        S.List(b, scroll, view, total, off =>
        {
            int ry = view.Y - off;
            for (int i = 0; i < answers.Length; i++)
            {
                int k = i;
                var row = new Rectangle(view.X, ry, view.Width, heights[i] - 6);
                ry += heights[i];
                if (!S.Visible(row)) continue;
                IClickableMenu.drawTextureBox(b, Game1.mouseCursors, new Rectangle(375, 357, 3, 3), row.X, row.Y, row.Width, row.Height, Color.White * (i == d.selectedResponse ? 1f : 0.55f), 4f, false);
                string text = answers[i].responseText;
                SpriteText.drawString(b, text, row.X + 24, row.Center.Y - SpriteText.getHeightOfString(text, inner - 24) / 2 + 4, 999999, inner - 24, color: Theme.Quill);
                S.Hot(row, () => Answer(d, k));
            }
        });
    }

    /// <summary>The same as clicking the answer on top: the first click finishes the typing, the next one answers.</summary>
    static void Answer(DialogueBox d, int i)
    {
        if (Box != d || d.transitioning) return;
        if (d.characterIndexInDialogue < d.getCurrentString().Length - 1) d.receiveLeftClick(0, 0);
        d.selectedResponse = i;
        d.receiveLeftClick(0, 0);
    }

    /// <summary>The game's dialogue frame.</summary>
    static void Frame(SpriteBatch b, Rectangle r)
    {
        var c = Game1.mouseCursors;
        void Corner(int x, int y, Rectangle src) => b.Draw(c, new Vector2(x, y), src, Color.White, 0f, Vector2.Zero, 4f, SpriteEffects.None, 0f);
        b.Draw(c, r, new Rectangle(306, 320, 16, 16), Color.White);
        b.Draw(c, new Rectangle(r.X, r.Y - 20, r.Width, 24), new Rectangle(275, 313, 1, 6), Color.White);
        b.Draw(c, new Rectangle(r.X + 12, r.Bottom, r.Width - 20, 32), new Rectangle(275, 328, 1, 8), Color.White);
        b.Draw(c, new Rectangle(r.X - 32, r.Y + 24, 32, r.Height - 28), new Rectangle(264, 325, 8, 1), Color.White);
        b.Draw(c, new Rectangle(r.Right, r.Y, 28, r.Height), new Rectangle(293, 324, 7, 1), Color.White);
        Corner(r.X - 44, r.Y - 28, new Rectangle(261, 311, 14, 13));
        Corner(r.Right - 8, r.Y - 28, new Rectangle(291, 311, 12, 11));
        Corner(r.Right - 8, r.Bottom - 8, new Rectangle(291, 326, 12, 12));
        Corner(r.X - 44, r.Bottom - 4, new Rectangle(261, 327, 14, 11));
    }
}
