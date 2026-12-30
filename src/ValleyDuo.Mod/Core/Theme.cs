using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewValley;

namespace ValleyDuo;

/// <summary>The colours of the second screen. They're read from the game's own menu art each time it loads, so any
/// interface recolour carries over by itself. When Earthy Recolour changes the world but nothing changed the menus,
/// the menus down here get matching earthy colours: softer wood, parchment and moss instead of orange and neon green.
/// The game's textures are never changed; toned copies stand in for them only while this screen is being drawn.</summary>
public static class Theme
{
    public static readonly string[] Modes = { "Auto", "Game", "Earthy", "Night" };
    /// <summary>Light letters on dark panels.</summary>
    public static bool Dark { get; private set; }
    /// <summary>For the game's hand-drawn lettering: null is its own brown.</summary>
    public static Color? Quill => Dark ? new Color(250, 236, 210) : null;
    public static string ModeName(string mode) => mode switch { "Game" => "Game's own", "Earthy" => "Earthy", "Night" => "Night", _ => "Automatic" };

    // ---------- the colours in use ----------

    public static Color Card { get; private set; }
    public static Color Wood { get; private set; }
    public static Color Edge { get; private set; }
    public static Color Ink { get; private set; }
    public static Color Faint { get; private set; }
    public static Color Good { get; private set; }
    public static Color Bad { get; private set; }
    /// <summary>Tints laid over a card: greyed out, and picked.</summary>
    public static Color Off { get; private set; }
    public static Color Lit { get; private set; }
    static Color shadow, deepShadow;

    /// <summary>The valley's hills for the backdrop, in the colours of the season.</summary>
    public static Texture2D Hills { get; private set; }
    static readonly Rectangle HillsSrc = new(0, 737, 640, 298);

    /// <summary>The game's evening skies, one pixel wide and never recoloured: a clear or rainy night, and green rain.
    /// On their own they can be stretched smoothly, without their neighbours in the sheet bleeding in.</summary>
    public static Texture2D Dusk { get; private set; }
    public static Texture2D GreenDusk { get; private set; }

    /// <summary>Earthy colours are wanted, whether they come from a mod or from here.</summary>
    public static bool Earthy { get; private set; }
    /// <summary>What's in use, for the Settings page.</summary>
    public static string Now { get; private set; } = "";

    // What the menu art looks like when no mod has touched it.
    static readonly Color CardWas = new(255, 210, 132), WoodWas = new(177, 78, 5), PanelWas = new(253, 188, 110);

    static IMonitor monitor;
    static bool earthyMod, dirty = true;
    static int dirtyAt;
    static string builtMode;
    static Season builtSeason;
    static Color builtInk;
    static Texture2D fromCursors, fromMenu, from16, cursors, menu, cursors16;
    static readonly Dictionary<Texture2D, Texture2D> maps = new();

    public static void Setup(IModHelper helper, IMonitor log)
    {
        monitor = log;
        earthyMod = helper.ModRegistry.GetAll().Any(m => m.Manifest.UniqueID.Contains("Earthy", StringComparison.OrdinalIgnoreCase));
        Plainly();
        // Recolours can change with the season or their own settings: the game reloads the art, and this follows.
        helper.Events.Content.AssetsInvalidated += (_, e) =>
        {
            if (e.NamesWithoutLocale.Any(n => n.IsEquivalentTo("LooseSprites/Cursors") || n.IsEquivalentTo("LooseSprites/Cursors_1_6") || n.IsEquivalentTo("Maps/MenuTiles") || n.StartsWith("LooseSprites/map"))) { dirty = true; dirtyAt = Game1.ticks; }
        };
    }

    /// <summary>Rebuilds the colours if the art, the season or the setting changed. True when it did.</summary>
    public static bool Refresh(ModConfig config)
    {
        var season = Context.IsWorldReady ? Game1.season : Season.Spring;
        bool moved = fromCursors != Game1.mouseCursors || fromMenu != Game1.menuTexture || from16 != Game1.mouseCursors_1_6 || builtInk != Game1.textColor || Hills?.IsDisposed == true || Dusk?.IsDisposed == true;
        if (!moved && !(dirty && Game1.ticks != dirtyAt) && builtMode == config.Colours && builtSeason == season) return false;
        if (Game1.mouseCursors == null || Game1.menuTexture == null) return false;
        dirty = false;
        builtInk = Game1.textColor;
        (fromCursors, fromMenu, from16, builtMode, builtSeason) = (Game1.mouseCursors, Game1.menuTexture, Game1.mouseCursors_1_6, config.Colours, season);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        try { Build(config.Colours, season); monitor.Log($"Colours: {Now}, ready in {clock.ElapsedMilliseconds} ms.", LogLevel.Trace); }
        catch (Exception ex)
        {
            monitor.LogOnce($"Couldn't match the colours, so the second screen uses the game's own: {ex}", LogLevel.Warn);
            Drop();
            Plainly();
        }
        return true;
    }

    static void Drop()
    {
        foreach (var t in new[] { cursors, menu, cursors16, Hills, Dusk, GreenDusk }.Concat(maps.Values)) t?.Dispose();
        cursors = menu = cursors16 = Hills = Dusk = GreenDusk = null;
        maps.Clear();
    }

    /// <summary>The game's own colours.</summary>
    static void Plainly()
    {
        Earthy = Dark = false;
        Now = "the game's own";
        (Card, Wood, Edge) = (CardWas, WoodWas, new Color(92, 32, 12));
        (Ink, Faint, Good, Bad) = (Game1.textColor, new Color(140, 84, 52), new Color(28, 104, 28), new Color(168, 28, 20));
        (Off, Lit) = (new Color(222, 188, 150), new Color(255, 236, 170));
        (shadow, deepShadow) = (Game1.textShadowColor, Game1.textShadowDarkerColor);
    }

    /// <summary>Goes up each time the colours or the map's art are read again.</summary>
    public static int Built { get; private set; }

    static void Build(string mode, Season season)
    {
        Built++;
        Drop();
        Plainly();
        // One row across the edge of the card, from the outside in.
        var row = Read(Game1.mouseCursors, new Rectangle(384, 382, 10, 1));
        var card = row[9];
        var edge = row.Take(5).Where(c => c.A > 200).OrderBy(Light).FirstOrDefault(Edge);
        // The middle of the frame, between its two darker lines.
        var wood = row[2].A > 200 ? row[2] : Wood;
        var panel = Read(Game1.menuTexture, new Rectangle(30, 286, 1, 1))[0];
        monitor.Log($"Menu art: card {card}, wood {wood}, edge {edge}, panel {panel}.", LogLevel.Trace);
        bool recoloured = Far(card, CardWas) || Far(wood, WoodWas) || Far(panel, PanelWas);

        bool night = mode == "Night" && Light(card) > 0.4f;
        Earthy = mode == "Earthy" || mode == "Auto" && earthyMod;
        bool tone = Earthy && !recoloured;
        if (night)
        {
            cursors = Copy(Game1.mouseCursors, Game1.mouseCursors.Bounds, AtNight, NightParts);
            // Slots and the outlines of empty equipment slots would vanish in the dark, so they're drawn light on dark.
            var tiles = new[] { 10, 40, 41, 42, 57, 68, 69, 70 }.Select(i => Game1.getSourceRectForStandardTileSheet(Game1.menuTexture, i)).Where(Game1.menuTexture.Bounds.Contains).ToArray();
            using (var plain = Copy(Game1.menuTexture, Game1.menuTexture.Bounds, SlotAtNight, tiles))
                menu = Copy(plain, plain.Bounds, AtNight, null, tiles);
            if (Game1.mouseCursors_1_6 != null) cursors16 = Copy(Game1.mouseCursors_1_6, Game1.mouseCursors_1_6.Bounds, AtNight, new[] { new Rectangle(257, 246, 16, 16) });
            (card, wood, edge) = (AtNight(card), AtNight(wood), AtNight(edge));
            recoloured = true;
        }
        if (recoloured) { (Card, Wood, Edge) = (card, wood, edge); Now = night ? "night" : "from your interface mod"; }
        if (tone)
        {
            cursors = Copy(Game1.mouseCursors, Game1.mouseCursors.Bounds, Earth);
            menu = Copy(Game1.menuTexture, Game1.menuTexture.Bounds, Earth);
            if (Game1.mouseCursors_1_6 != null) cursors16 = Copy(Game1.mouseCursors_1_6, Game1.mouseCursors_1_6.Bounds, Earth);
            (Card, Wood, Edge) = (Earth(card), Earth(wood), Earth(edge));
            Now = "earthy";
        }
        if (recoloured || tone)
        {
            // Text keeps the game's colour unless it would be hard to read on this card.
            bool dark = Dark = Light(Card) < 0.4f;
            Ink = tone ? new Color(60, 44, 34) : Readable(Game1.textColor, Card) ? Game1.textColor : dark ? new Color(250, 240, 222) : new Color(44, 28, 24);
            Faint = Mix(Ink, Card, 0.36f);
            Good = dark ? new Color(150, 220, 120) : tone ? new Color(66, 98, 40) : Good;
            Bad = dark ? new Color(255, 140, 116) : tone ? new Color(158, 54, 38) : Bad;
            var off = Mix(Card, Wood, 0.45f);
            Off = Over(off, Card, 0.93f);
            Lit = dark ? new Color(255, 255, 255) : new Color(255, 236, 178);
            shadow = dark ? Mix(Card, Color.Black, 0.45f) : Mix(Card, Wood, 0.42f);
            deepShadow = dark ? Mix(Card, Color.Black, 0.6f) : Mix(Card, Wood, 0.55f);
            if (night)
            {
                // Cards are too dark to darken further, so what's picked gets lighter wood instead.
                Off = new Color(150, 140, 135);
                Lit = new Color(255, 255, 255);
            }
        }

        Dusk = Copy(Game1.mouseCursors, new Rectangle(639, 858, 1, 184), c => c);
        GreenDusk = Copy(Game1.mouseCursors, new Rectangle(640, 858, 1, 184), c => c);
        Hills = Copy(Game1.mouseCursors, HillsSrc, c =>
        {
            if (Earthy) c = Haze(Earth(c));
            return season switch { Season.Fall => Autumn(c), Season.Winter => Snow(c), _ => c };
        });
    }

    // Where panels, tabs, the clock and the dialogue frame sit in the game's sheet. Icons between them keep their colours.
    static readonly Rectangle[] NightParts = { new(384, 373, 18, 18), new(0, 368, 144, 16), new(333, 431, 71, 41), new(261, 311, 62, 28), new(375, 357, 3, 3), new(300, 313, 24, 24) };

    /// <summary>Paper turns to dark wood; the wooden frames only lose some light.</summary>
    static Color AtNight(Color c)
    {
        var (h, s, v) = Hsv(c);
        bool warm = h is >= 8 and <= 56;
        if (!warm && !(h < 8 || h > 330)) return c;
        if (!warm) return v < 0.35f ? Rgb(h, s * 0.7f, v * 0.6f, c.A) : c;
        float paper = Math.Clamp((v - 0.6f) / 0.25f, 0f, 1f) * Math.Clamp((0.82f - s) / 0.14f, 0f, 1f);
        return Rgb(h + (24f - h) * paper * 0.6f, MathHelper.Lerp(s * 0.8f, 0.34f + s * 0.12f, paper), MathHelper.Lerp(v * 0.58f, 0.10f + v * 0.13f, paper), c.A);
    }

    static Color SlotAtNight(Color c)
    {
        var (h, s, v) = Hsv(c);
        return Rgb(26f, 0.42f, Math.Clamp(0.13f + (1f - Light(c)) * 0.75f, 0.13f, 0.42f), c.A);
    }

    // ---------- standing in for the game's art ----------

    static bool on;
    static (Texture2D cursors, Texture2D menu, Texture2D c16, Color ink, Color shadow, Color deep) real;

    /// <summary>Everything drawn until <see cref="End"/>, by the game's own drawing code too, uses these colours.</summary>
    public static void Begin()
    {
        if (on) return;
        real = (Game1.mouseCursors, Game1.menuTexture, Game1.mouseCursors_1_6, Game1.textColor, Game1.textShadowColor, Game1.textShadowDarkerColor);
        on = true;
        if (cursors != null) Game1.mouseCursors = cursors;
        if (menu != null) Game1.menuTexture = menu;
        if (cursors16 != null) Game1.mouseCursors_1_6 = cursors16;
        (Game1.textColor, Game1.textShadowColor, Game1.textShadowDarkerColor) = (Ink, shadow, deepShadow);
    }

    public static void End()
    {
        if (!on) return;
        on = false;
        (Game1.mouseCursors, Game1.menuTexture, Game1.mouseCursors_1_6, Game1.textColor, Game1.textShadowColor, Game1.textShadowDarkerColor) = real;
    }

    /// <summary>Draws something with the game's real art, like the world itself.</summary>
    public static void Untouched(Action draw)
    {
        bool was = on;
        End();
        try { draw(); } finally { if (was) Begin(); }
    }

    /// <summary>A colour picked in code, toned to match.</summary>
    public static Color Tone(Color c) => Earthy ? Earth(c) : c;

    /// <summary>A map picture to match: toned if it's the game's own, left alone if a mod already recoloured it.</summary>
    public static Texture2D Map(Texture2D tex)
    {
        if (!Earthy || tex == null) return tex;
        if (!maps.TryGetValue(tex, out var mine))
        {
            maps[tex] = mine = null;
            try { if (KnownMaps.Contains(Mark(tex))) maps[tex] = mine = Copy(tex, tex.Bounds, Earth); }
            catch (Exception ex) { monitor.LogOnce($"Couldn't tone the map: {ex.Message}", LogLevel.Debug); }
        }
        return mine ?? tex;
    }

    // Fingerprints of the game's own map pictures, all seasons and farm types.
    static readonly HashSet<uint> KnownMaps = new() { 292648789, 3003531209, 2769133152, 1096193499, 2993792088 };

    public static uint Mark(Texture2D tex)
    {
        var px = Read(tex, tex.Bounds);
        uint h = 2166136261;
        for (int i = 0; i < px.Length; i += 97) h = (h ^ px[i].PackedValue) * 16777619;
        return h;
    }

    // ---------- colour work ----------

    static Color[] Read(Texture2D tex, Rectangle r)
    {
        var px = new Color[r.Width * r.Height];
        tex.GetData(0, r, px, 0, px.Length);
        return px;
    }

    /// <param name="only">The parts to change; null for all of it.</param>
    static Texture2D Copy(Texture2D tex, Rectangle r, Func<Color, Color> change, Rectangle[] only = null, Rectangle[] except = null)
    {
        if (except != null)
        {
            var kept = Read(tex, r);
            var all = kept.Select(c => c.A > 0 ? change(c) : c).ToArray();
            foreach (var part in except)
                for (int y = part.Top; y < part.Bottom; y++) Array.Copy(kept, y * r.Width + part.Left, all, y * r.Width + part.Left, part.Width);
            var rest = new Texture2D(tex.GraphicsDevice, r.Width, r.Height) { Name = "ValleyDuo " + tex.Name };
            rest.SetData(all);
            return rest;
        }
        var px = Read(tex, r);
        if (only != null)
        {
            foreach (var part in only.Select(p => Rectangle.Intersect(p, r)))
                for (int y = part.Top; y < part.Bottom; y++)
                    for (int x = part.Left; x < part.Right; x++)
                        if (px[y * r.Width + x].A > 0) px[y * r.Width + x] = change(px[y * r.Width + x]);
            var some = new Texture2D(tex.GraphicsDevice, r.Width, r.Height) { Name = "ValleyDuo " + tex.Name };
            some.SetData(px);
            return some;
        }
        // Pixel art has few colours, so each one is only worked out once.
        var known = new Dictionary<uint, Color>();
        for (int i = 0; i < px.Length; i++)
        {
            if (px[i].A == 0) continue;
            uint key = px[i].PackedValue;
            if (!known.TryGetValue(key, out var c)) known[key] = c = change(px[i]);
            px[i] = c;
        }
        var copy = new Texture2D(tex.GraphicsDevice, r.Width, r.Height) { Name = "ValleyDuo " + tex.Name };
        copy.SetData(px);
        return copy;
    }

    static float Light(Color c) => (c.R * 0.299f + c.G * 0.587f + c.B * 0.114f) / 255f;
    static float Strength(Color c) => Math.Max(c.R, Math.Max(c.G, c.B)) - Math.Min(c.R, Math.Min(c.G, c.B));
    static bool Far(Color a, Color b) => Math.Abs(a.R - b.R) + Math.Abs(a.G - b.G) + Math.Abs(a.B - b.B) > 36;
    static bool Readable(Color text, Color on) => Math.Abs(Light(text) - Light(on)) > 0.42f;
    static Color Mix(Color a, Color b, float t) => Color.Lerp(a, b, t);
    static Color Over(Color want, Color on, float k) => new(Part(want.R, on.R, k), Part(want.G, on.G, k), Part(want.B, on.B, k));
    static float Part(int want, int on, float k) => Math.Clamp(want / (float)Math.Max(1, on), 0f, 1f) * k;

    /// <summary>1 inside the range, easing to 0 over the last few degrees, so shades next to each other never jump apart.</summary>
    static float Within(float h, float from, float to, float ease) =>
        Math.Clamp(Math.Min((h - from) / ease + 1f, (to - h) / ease + 1f), 0f, 1f);

    /// <summary>Orange wood to weathered oak, bright paper to parchment, neon green to moss, sharp blue to dusk blue.
    /// Reds (hearts, health, warnings) and small golds keep their punch.</summary>
    static Color Earth(Color c)
    {
        var (h, s, v) = Hsv(c);
        if (s < 0.02f) return c;
        float brown = Within(h, 10, 46, 6), green = Within(h, 70, 168, 8), blue = Within(h, 176, 262, 8);
        // Dark reddish outlines belong to the wood.
        if (h > 330 || h < 10) brown = Math.Max(brown, Math.Clamp((0.42f - v) / 0.12f, 0f, 1f));
        float gold = Within(h, 41, 64, 4) * Math.Clamp((s - 0.55f) / 0.15f, 0f, 1f) * Math.Clamp((v - 0.8f) / 0.1f, 0f, 1f);
        brown *= 1f - gold;
        float hue = h > 330 ? h - 360 : h;
        hue += (33f - hue) * 0.55f * brown + (82f - hue) * 0.55f * green * (1 - brown) + (208f - hue) * 0.4f * blue;
        s *= 1f - 0.36f * brown - 0.42f * green * (1 - brown) - 0.38f * blue - 0.12f * gold;
        v *= 1f - 0.055f * brown - 0.2f * green * (1 - brown) - 0.06f * blue;
        return Rgb(hue, s, v, c.A);
    }

    /// <summary>The far hills a little softer still, so the panels in front stand out.</summary>
    static Color Haze(Color c) { var (h, s, v) = Hsv(c); return Rgb(h + Within(h, 70, 150, 10) * (88f - h) * 0.45f, s * 0.82f, v * 0.97f, c.A); }

    static Color Autumn(Color c)
    {
        var (h, s, v) = Hsv(c);
        float green = Within(h, 52, 196, 8);
        float to = Math.Clamp(46f - (h - 70f) * 0.22f, 20f, 46f);
        return Rgb(h + (to - h) * green, s * (1f + (Earthy ? 0.1f : -0.12f) * green), v * (1f + 0.04f * green), c.A);
    }

    static Color Snow(Color c)
    {
        var (_, _, v) = Hsv(c);
        return Rgb(212f, 0.30f - 0.24f * v, 0.36f + 0.62f * v, c.A);
    }

    static (float h, float s, float v) Hsv(Color c)
    {
        float r = c.R / 255f, g = c.G / 255f, b = c.B / 255f, max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), d = max - min;
        if (d <= 0f) return (0f, 0f, max);
        float h = max == r ? (g - b) / d : max == g ? (b - r) / d + 2f : (r - g) / d + 4f;
        return ((h * 60f + 360f) % 360f, d / max, max);
    }

    static Color Rgb(float h, float s, float v, byte a)
    {
        h = (h % 360f + 360f) % 360f / 60f;
        s = Math.Clamp(s, 0f, 1f); v = Math.Clamp(v, 0f, a / 255f);
        float x(float n) { float k = (n + h) % 6f; return v - v * s * Math.Max(0f, Math.Min(k, Math.Min(4f - k, 1f))); }
        return new Color((byte)MathF.Round(x(5) * 255), (byte)MathF.Round(x(3) * 255), (byte)MathF.Round(x(1) * 255), a);
    }
}
