using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using StardewValley.Menus;
using SObject = StardewValley.Object;

namespace ValleyDuo;

/// <summary>Things that open over a page: item details, the number pad, short messages and the item under your finger.</summary>
public sealed partial class Shell
{
    // ---------- short messages ----------

    string toast;
    int toastUntil;

    public void Say(string text)
    {
        if (string.IsNullOrEmpty(text)) return;
        toast = text; toastUntil = Game1.ticks + 170;
        Redraw();
    }

    void DrawToast(SpriteBatch b)
    {
        var lines = Ui.Lines(toast, W - 200);
        int n = Math.Min(3, lines.Length), w = 0;
        for (int i = 0; i < n; i++) w = Math.Max(w, (int)Ui.Size(lines[i].TrimEnd()).X);
        int h = 40 + n * Ui.Big.LineSpacing;
        var area = current.Full ? new Rectangle(0, 0, W, H) : panel;
        var r = new Rectangle(area.Center.X - (w + 64) / 2, area.Bottom - h - 24, w + 64, h);
        Ui.Card(b, r);
        for (int i = 0; i < n; i++) Ui.Text(b, lines[i].TrimEnd(), r.X + 32, r.Y + 24 + i * Ui.Big.LineSpacing);
    }

    void DrawDragged(SpriteBatch b)
    {
        if (BagItem(dragSlot) is not Item item) return;
        // Bigger than its slot and above the fingertip, so you can see it.
        Scaled(b, 2f, () => DrawStack(b, item, new Rectangle(now.X / 2 - 32, now.Y / 2 - 56, 64, 64), 1f, 1f));
    }

    // ---------- number pad ----------

    // Android's keyboard can't open on a window that never takes focus, so amounts get their own pad.
    int numpadMax, numpadShown;
    string numpadText = "", numpadWhat = "";
    Action<int> numpadDone;
    static readonly string[] Keys = { "1", "2", "3", "4", "5", "6", "7", "8", "9", "Del", "0", "OK" };

    /// <param name="what">What the number is for, shown above it.</param>
    public void AskNumber(string what, int current, int max, Action<int> done)
    {
        numpadWhat = what; numpadShown = current; numpadMax = Math.Max(1, max); numpadText = ""; numpadDone = done;
        Redraw();
    }

    void DrawNumpad(SpriteBatch b)
    {
        Cover();
        Hot(new Rectangle(0, 0, W, H), () => numpadMax = 0, glow: false);
        int kw = 144, kh = Math.Min(112, (H - 290) / 4), w = kw * 3 + 56, h = kh * 4 + 210;
        var box = new Rectangle((W - w) / 2, (H - h) / 2, w, h);
        Ui.Panel(b, box);
        Hot(box, () => { }, glow: false);
        Ui.Centered(b, numpadWhat, new Rectangle(box.X + 28, box.Y + 24, w - 56, 48), Ui.Faint);
        var field = new Rectangle(box.X + 28, box.Y + 78, w - 56, 88);
        Ui.Card(b, field);
        Ui.Text(b, numpadText.Length > 0 ? numpadText : numpadShown.ToString(), field.X + 28, field.Y + 22, numpadText.Length > 0 ? Ui.Ink : Ui.Faint);
        Ui.Right(b, $"up to {numpadMax}", field.Right - 28, field.Y + 22, Ui.Faint);
        for (int i = 0; i < Keys.Length; i++)
        {
            string key = Keys[i];
            Button(b, new Rectangle(box.X + 28 + i % 3 * kw, box.Y + 178 + i / 3 * kh, kw - 6, kh - 6), key, () => PressKey(key), on: key == "OK");
        }
    }

    void PressKey(string key)
    {
        // Already closed: a second tap on OK can arrive before the pad is gone from the picture.
        if (numpadMax <= 0) return;
        Game1.playSound("smallSelect");
        if (key == "Del") numpadText = numpadText.Length > 0 ? numpadText[..^1] : "";
        else if (key == "OK")
        {
            int max = numpadMax;
            numpadMax = 0;
            numpadDone?.Invoke(Math.Clamp(int.TryParse(numpadText, out int n) ? n : numpadShown, 1, max));
        }
        else if (numpadText.Length < 5) numpadText = (numpadText + key).TrimStart('0');
    }

    // ---------- keyboard ----------

    // Letters for searching, for the same reason as the number pad. What's found shows above it while you type.
    string typed = "";
    Action<string> typing;
    static readonly string[] Letters = { "QWERTYUIOP", "ASDFGHJKL'", "ZXCVBNM-" };

    public bool Typing => typing != null;
    public void Type(string start, Action<string> changed) { typed = start ?? ""; typing = changed; Redraw(); }
    public void TestType(string s) { typed += s; typing?.Invoke(typed); Redraw(); }
    public void StopTyping() { typing = null; Redraw(); }

    void DrawKeyboard(SpriteBatch b)
    {
        int kh = 84, w = Math.Min(W - 16, 1240), kw = (w - 48) / 10, h = kh * 4 + 44;
        var box = new Rectangle((W - w) / 2, H - h - 4, w, h);
        hits.RemoveAll(hit => hit.Area.Intersects(box));
        drops.Clear();
        Ui.Panel(b, box);
        Hot(box, () => { }, glow: false);
        int x0 = box.X + (w - kw * 10) / 2, y = box.Y + 22;
        void Press(string t) { typed = t.Length > 24 ? typed : t; Game1.playSound("cowboy_monsterhit"); typing?.Invoke(typed); }
        for (int row = 0; row < 3; row++, y += kh)
            for (int i = 0; i < Letters[row].Length; i++)
            {
                string key = Letters[row][i].ToString();
                Button(b, new Rectangle(x0 + i * kw, y, kw - 6, kh - 6), key, () => Press(typed + (typed.Length == 0 ? key : key.ToLowerInvariant())));
            }
        Button(b, new Rectangle(x0 + 8 * kw, y - kh, kw * 2 - 6, kh - 6), "Delete", () => Press(typed.Length > 0 ? typed[..^1] : ""));
        Button(b, new Rectangle(x0, y, kw * 2 - 6, kh - 6), "Clear", () => Press(""));
        Button(b, new Rectangle(x0 + 2 * kw, y, kw * 6 - 6, kh - 6), "Space", () => { if (typed.Length > 0) Press(typed + " "); });
        Button(b, new Rectangle(x0 + 8 * kw, y, kw * 2 - 6, kh - 6), "Done", StopTyping, on: true);
    }

    // ---------- item details ----------

    // The game's own tooltip, so lines other mods add to it (prices, bundles, who loves it) are here as well.
    Item infoItem;
    bool infoDirty;
    RenderTarget2D infoTarget;
    Point infoSize;
    readonly Scroll infoScroll = new();
    const int InfoW = 1100, InfoH = 1400;

    public void ShowInfo(Item item)
    {
        if (item == null) return;
        infoItem = item; infoDirty = true; infoScroll.Y = 0;
        Game1.playSound("bigSelect");
        Redraw();
    }

    /// <summary>Draws the tooltip into its own picture before the frame starts: switching pictures halfway through would wipe the frame.</summary>
    public void Prepare(GraphicsDevice gd, SpriteBatch b)
    {
        if (infoItem == null || !infoDirty) return;
        infoDirty = false;
        infoSize = Point.Zero;
        if (infoTarget == null || infoTarget.IsDisposed) infoTarget = new RenderTarget2D(gd, InfoW, InfoH);
        gd.SetRenderTarget(infoTarget);
        gd.Clear(Color.Transparent);
        b.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp);
        try { IClickableMenu.drawHoverText(b, Game1.parseText(infoItem.getDescription(), Game1.smallFont, 420), Game1.smallFont, 0, 0, -1, infoItem.DisplayName, Edible(infoItem), BuffLines(infoItem), infoItem, overrideX: 0, overrideY: 0); }
        finally { b.End(); gd.SetRenderTarget(null); }
        var pixels = new Color[InfoW * InfoH];
        infoTarget.GetData(pixels);
        int w = 0, h = 0;
        for (int y = 0; y < InfoH; y++)
            for (int x = 0; x < InfoW; x++)
                if (pixels[y * InfoW + x].A > 0) { if (x >= w) w = x + 1; h = y + 1; }
        infoSize = new Point(w, h);
    }

    static int Edible(Item item) => item is SObject o && o.edibility.Value != -300 ? o.edibility.Value : -1;

    static string[] BuffLines(Item item)
    {
        if (item is not SObject o || o.edibility.Value == -300 || !Game1.objectData.TryGetValue(item.ItemId, out var data)) return null;
        var effects = new StardewValley.Buffs.BuffEffects();
        int duration = int.MinValue;
        foreach (var buff in SObject.TryCreateBuffsFromData(data, item.Name, item.DisplayName, 1f, item.ModifyItemBuffs))
        {
            effects.Add(buff.effects);
            if (buff.millisecondsDuration == -2 || (buff.millisecondsDuration > duration && duration != -2)) duration = buff.millisecondsDuration;
        }
        if (!effects.HasAnyValue()) return null;
        var lines = effects.ToLegacyAttributeFormat();
        if (duration != -2) lines[12] = " " + Utility.getMinutesSecondsStringFromMilliseconds(duration);
        return lines;
    }

    void DrawInfo(SpriteBatch b)
    {
        Cover();
        Hot(new Rectangle(0, 0, W, H), () => { infoItem = null; Game1.playSound("bigDeSelect"); }, glow: false);
        if (infoTarget == null || infoSize.X == 0) return;
        var area = current.Full ? new Rectangle(40, 40, W - 80, H - 80) : panel;
        // One and a half times the game's tooltip where that fits: this screen is read from further away than it looks.
        float k = infoSize.X * 1.5f <= area.Width - 32 ? 1.5f : 1f;
        int w = (int)(infoSize.X * k), h = (int)(infoSize.Y * k), shown = Math.Min(h, area.Height - 16);
        var view = new Rectangle(area.X + (area.Width - w) / 2, area.Y + (area.Height - shown) / 2, w, shown);
        List(b, infoScroll, view, h, off => b.Draw(infoTarget, new Vector2(view.X, view.Y - off), new Rectangle(0, 0, infoSize.X, infoSize.Y), Color.White, 0f, Vector2.Zero, k, SpriteEffects.None, 0f));
        if (current is not AlmanacPage && current.Heading == null && !current.Full && !Config.HiddenTabs.Contains("Almanac") && infoItem is SObject)
        {
            var more = new Rectangle(area.Center.X - 150, Math.Min(view.Bottom + 8, area.Bottom - 84), 300, 76);
            var item = infoItem;
            Button(b, more, "Look it up", () => PageAs<AlmanacPage>("Almanac").Show(item));
        }
    }
}
