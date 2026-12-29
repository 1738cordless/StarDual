using System;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using StardewValley.BellsAndWhistles;
using StardewValley.Menus;

namespace ValleyDuo;

/// <summary>Drawing helpers. One unit here is one pixel of the game's own UI at 100%, so everything the game
/// draws (boxes, tabs, items, fonts) keeps its normal size and sharpness.</summary>
public static class Ui
{
    // LooseSprites/Cursors.
    public static readonly Rectangle BoxSrc = new(384, 373, 18, 18), ButtonSrc = new(432, 439, 9, 9),
        Dice = new(381, 361, 10, 10), Coin = new(193, 373, 9, 10), HeartFull = new(211, 428, 7, 6), HeartEmpty = new(218, 428, 7, 6),
        Gift = new(229, 410, 14, 14), CheckOff = new(227, 425, 9, 9), CheckOn = new(236, 425, 9, 9),
        ArrowLeft = new(352, 495, 12, 11), ArrowRight = new(365, 495, 12, 11), ArrowUp = new(421, 459, 11, 12), ArrowDown = new(421, 472, 11, 12),
        Selected = new(194, 388, 16, 16);

    static readonly Rectangle PanelSrc = new(0, 256, 60, 60), SlotSrc = new(128, 128, 64, 64);

    // All colours follow the menu art in use; see Theme.
    public static Color Ink => Theme.Ink;
    public static Color Faint => Theme.Faint;
    public static Color Off => Theme.Off;
    public static Color Lit => Theme.Lit;
    public static Color Good => Theme.Good;
    public static Color Bad => Theme.Bad;

    public static SpriteFont Big => Game1.dialogueFont;
    public static SpriteFont Small => Game1.smallFont;

    // ---------- boxes ----------

    /// <summary>The game's menu panel: parchment with the brown wooden edge.</summary>
    public static void Panel(SpriteBatch b, Rectangle r, float alpha = 1f) =>
        IClickableMenu.drawTextureBox(b, Game1.menuTexture, PanelSrc, r.X, r.Y, r.Width, r.Height, Color.White * alpha, 1f, false);

    /// <summary>The lighter tooltip box, used for cards and buttons.</summary>
    public static void Card(SpriteBatch b, Rectangle r, Color? tint = null)
    {
        IClickableMenu.drawTextureBox(b, Game1.mouseCursors, BoxSrc, r.X, r.Y, r.Width, r.Height, tint ?? Color.White, 4f, false);
        // A tint can only darken, so on dark panels a picked card is lit up from above instead.
        if (Theme.Dark && tint == Lit) Fill(b, new Rectangle(r.X + 16, r.Y + 16, r.Width - 32, r.Height - 32), new Color(255, 220, 160) * 0.2f);
    }

    public static void Fill(SpriteBatch b, Rectangle r, Color c) => b.Draw(Game1.staminaRect, r, c);

    /// <summary>A soft shadow on the scenery behind a box, so it stands out from the hills.</summary>
    public static void Shade(SpriteBatch b, Rectangle r)
    {
        Fill(b, new Rectangle(r.X + 4, r.Bottom - 4, r.Width - 4, 12), Color.Black * 0.22f);
        Fill(b, new Rectangle(r.Right - 4, r.Y + 12, 8, r.Height - 16), Color.Black * 0.22f);
    }

    /// <summary>The thin divider line the game's menus use, in miniature.</summary>
    public static void Rule(SpriteBatch b, int x, int y, int w)
    {
        Fill(b, new Rectangle(x, y, w, 4), Theme.Wood * 0.6f);
        Fill(b, new Rectangle(x, y + 4, w, 4), Color.Lerp(Theme.Card, Color.White, 0.4f) * 0.7f);
    }

    public static void Frame(SpriteBatch b, Rectangle r, Color c, int edge = 4)
    {
        Fill(b, new Rectangle(r.X, r.Y, r.Width, edge), c);
        Fill(b, new Rectangle(r.X, r.Bottom - edge, r.Width, edge), c);
        Fill(b, new Rectangle(r.X, r.Y + edge, edge, r.Height - edge * 2), c);
        Fill(b, new Rectangle(r.Right - edge, r.Y + edge, edge, r.Height - edge * 2), c);
    }

    public static void Icon(SpriteBatch b, Texture2D tex, Rectangle src, float x, float y, float scale, Color? c = null)
    {
        if (tex != null) b.Draw(tex, new Vector2(x, y), src, c ?? Color.White, 0f, Vector2.Zero, scale, SpriteEffects.None, 0f);
    }

    public static void Cursor(SpriteBatch b, Rectangle src, float x, float y, float scale = 4f, Color? c = null) => Icon(b, Game1.mouseCursors, src, x, y, scale, c);

    // ---------- text ----------

    public static Vector2 Size(string s, SpriteFont font = null) => (font ?? Big).MeasureString(Safe(s, font ?? Big));

    /// <summary>Text as the game writes it in menus: brown with a soft shadow.</summary>
    public static void Text(SpriteBatch b, string s, float x, float y, Color? c = null, SpriteFont font = null, bool shadow = true)
    {
        font ??= Big;
        s = Safe(s, font);
        if (s.Length == 0) return;
        var at = new Vector2((int)x, (int)y);
        if (Theme.Dark && c == null) c = Ink;
        if (shadow) Utility.drawTextWithShadow(b, s, font, at, c ?? Ink);
        else b.DrawString(font, s, at, c ?? Ink);
    }

    public static void Centered(SpriteBatch b, string s, Rectangle r, Color? c = null, SpriteFont font = null)
    {
        s = Fit(s, r.Width, font);
        var size = Size(s, font);
        Text(b, s, r.X + (r.Width - size.X) / 2, r.Y + (r.Height - size.Y) / 2 + 3, c, font);
    }

    public static void Right(SpriteBatch b, string s, float right, float y, Color? c = null, SpriteFont font = null) =>
        Text(b, s, right - Size(s, font).X, y, c, font);

    /// <summary>Text with a dark edge, for drawing over scenery.</summary>
    public static void Outlined(SpriteBatch b, string s, float x, float y, Color c, SpriteFont font = null)
    {
        font ??= Big;
        s = Safe(s, font);
        var at = new Vector2((int)x, (int)y);
        foreach (var d in Around) b.DrawString(font, s, at + d, Theme.Edge);
        b.DrawString(font, s, at, c);
    }

    static readonly Vector2[] Around = { new(-3, 0), new(3, 0), new(0, -3), new(0, 3), new(-2, -2), new(2, 2), new(2, -2), new(-2, 2) };

    /// <summary>Cuts text that is too wide and ends it with dots.</summary>
    public static string Fit(string s, float width, SpriteFont font = null)
    {
        font ??= Big;
        s = Safe(s, font);
        if (font.MeasureString(s).X <= width) return s;
        int lo = 0, hi = s.Length;
        while (lo < hi)
        {
            int mid = (lo + hi + 1) / 2;
            if (font.MeasureString(s[..mid].TrimEnd() + "...").X <= width) lo = mid; else hi = mid - 1;
        }
        return s[..lo].TrimEnd() + "...";
    }

    /// <summary>Word-wraps into at most <paramref name="maxLines"/> lines and returns the y below the last one.</summary>
    public static float Wrap(SpriteBatch b, string s, float x, float y, int width, int maxLines, Color? c = null, SpriteFont font = null)
    {
        font ??= Big;
        var lines = Lines(s, width, font);
        for (int i = 0; i < Math.Min(lines.Length, maxLines); i++)
        {
            string line = lines[i].TrimEnd();
            if (i == maxLines - 1 && lines.Length > maxLines) line = Fit(line + " " + lines[i + 1].Trim() + " ......", width, font);
            Text(b, line, x, y, c, font);
            y += font.LineSpacing;
        }
        return y;
    }

    public static string[] Lines(string s, int width, SpriteFont font = null)
    {
        font ??= Big;
        s = Safe(s, font);
        return s.Length == 0 ? Array.Empty<string>() : Game1.parseText(s, font, width).Replace("\r", "").Split('\n');
    }

    /// <summary>Names from other mods can hold characters the game's fonts don't have, which would throw.</summary>
    static string Safe(string s, SpriteFont font)
    {
        if (string.IsNullOrEmpty(s)) return "";
        if (font.DefaultCharacter.HasValue) return s;
        bool ok = true;
        foreach (char ch in s) if (ch != '\n' && ch != '\r' && !Has(font, ch)) { ok = false; break; }
        return ok ? s : new string(s.Select(ch => ch is '\n' or '\r' || Has(font, ch) ? ch : Has(font, '?') ? '?' : ' ').ToArray());
    }

    static bool Has(SpriteFont font, char ch) => font.Characters.Contains(ch);

    /// <summary>The game's hand-drawn lettering, centred.</summary>
    public static void Title(SpriteBatch b, string s, int cx, int y, Color? c = null) =>
        SpriteText.drawStringHorizontallyCenteredAt(b, s, cx, y, 999999, -1, 999999, 1f, 0.88f, false, c);

    // ---------- items ----------

    public static void SlotFrame(SpriteBatch b, Rectangle r, float alpha = 1f) => b.Draw(Game1.menuTexture, r, SlotSrc, Color.White * alpha);

    /// <summary>An item's icon alone, filling a size-by-size box.</summary>
    public static void Item(SpriteBatch b, ISalable item, float x, float y, int size = 64, float alpha = 1f)
    {
        if (item == null) return;
        float scale = size / 64f;
        try { item.drawInMenu(b, new Vector2(x - 32 * (1 - scale), y - 32 * (1 - scale)), scale, alpha, 0.9f, StackDrawType.Hide, Color.White, false); }
        catch (Exception) { Fill(b, new Rectangle((int)x + size / 4, (int)y + size / 4, size / 2, size / 2), Faint * 0.4f); }
    }

    public static void Weather(SpriteBatch b, int icon, float x, float y, float scale = 4f)
    {
        if (icon == 999) Icon(b, Game1.mouseCursors_1_6, new Rectangle(243, 293, 12, 8), x, y, scale);
        else Cursor(b, new Rectangle(317 + 12 * icon, 421, 12, 8), x, y, scale);
    }

    static readonly System.Collections.Generic.Dictionary<string, int> headTops = new();

    /// <summary>The head from a villager's sprite, 16x16 art. Short and tall people start at different rows, so the
    /// first row with anything in it is looked up once per sprite.</summary>
    public static void Head(SpriteBatch b, NPC npc, float x, float y, float scale = 4f)
    {
        try
        {
            if (npc?.Sprite?.Texture is not Texture2D tex) return;
            var src = npc.getMugShotSourceRect();
            string key = $"{npc.Sprite.textureName.Value} {src} {tex.Width}x{tex.Height}";
            if (!headTops.TryGetValue(key, out int top))
            {
                var area = Rectangle.Intersect(new Rectangle(src.X, src.Y, src.Width, Math.Max(24, src.Height)), tex.Bounds);
                var pixels = new Color[area.Width * area.Height];
                tex.GetData(0, area, pixels, 0, pixels.Length);
                top = Math.Clamp(Math.Max(0, Array.FindIndex(pixels, c => c.A > 0)) / area.Width - 1, 0, Math.Max(0, area.Height - 16));
                headTops[key] = top;
            }
            Icon(b, tex, new Rectangle(src.X, src.Y + top, src.Width, 16), x, y, scale);
        }
        catch (Exception) { }
    }

    /// <summary>One line, in the big font if it fits and the small one if not, centred on a height.</summary>
    public static void Name(SpriteBatch b, string s, float x, float cy, float width, Color? c = null)
    {
        bool big = Size(s).X <= width;
        var font = big ? Big : Small;
        Text(b, Fit(s, width, font), x, cy - Size("Ag", font).Y / 2 + 3, c, font);
    }

    public static void Portrait(SpriteBatch b, NPC npc, int x, int y, int size = 128)
    {
        SlotFrame(b, new Rectangle(x, y, size + 16, size + 16));
        Texture2D tex = null;
        try { tex = npc.Portrait; } catch (Exception) { }
        if (tex != null) b.Draw(tex, new Rectangle(x + 8, y + 8, size, size), new Rectangle(0, 0, 64, 64), Color.White);
        else Head(b, npc, x + 8 + (size - 64) / 2, y + 8 + (size - 64) / 2);
    }

    public static void Hearts(SpriteBatch b, int hearts, int max, int x, int y, float scale = 4f)
    {
        for (int i = 0; i < max; i++) Cursor(b, i < hearts ? HeartFull : HeartEmpty, x + i * 8 * scale, y, scale);
    }

    public static void Money(SpriteBatch b, int amount, float x, float y, Color? c = null)
    {
        Cursor(b, Coin, x, y + 6);
        Text(b, Utility.getNumberWithCommas(amount), x + 44, y, c);
    }
}
