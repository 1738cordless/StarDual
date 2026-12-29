using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using StardewValley.WorldMaps;

namespace ValleyDuo;

/// <summary>The game's world map with you and everyone you've met on it.</summary>
public sealed class MapView : View, IForget
{
    readonly List<(NPC npc, MapAreaPositionWithContext at)> found = new();
    string pick;
    int foundAt = -999;
    MapAreaPositionWithContext? me;

    // ---------- zoom ----------

    static readonly float[] Steps = { 1f, 1.5f, 2f, 3f, 4f };
    int step;
    /// <summary>The zoom being drawn, on its way to the step that was picked.</summary>
    float shown = 1f;
    /// <summary>The spot in the middle, as a part of the map's size. Null follows you, or whoever is marked.</summary>
    Vector2? look;
    /// <summary>The part of the page that shows map, and where the whole map lies behind it.</summary>
    Rectangle window, whole;
    readonly List<(Rectangle area, string name)> faces = new();
    Point grabbedAt;
    Vector2 placeAt;
    bool grabbed, panned;

    /// <summary>Where the zoom started, and how far it has come: 1 is there.</summary>
    float zoomFrom = 1f, zoomed = 1f;
    /// <summary>The map's exact place, between whole pixels, so slow movement doesn't jerk.</summary>
    Vector2 place;
    /// <summary>How far a flicked map still moves each tick.</summary>
    Vector2 glide;
    Point lastAt;
    int lastTick;
    readonly SmoothMap smooth = new();
    readonly List<MapAreaTexture> parts = new();
    static readonly RasterizerState Cut = new() { ScissorTestEnable = true, CullMode = CullMode.None };

    bool Zoomed => step > 0 || shown > 1f;
    public override bool Lively => zoomed < 1f || glide != Vector2.Zero || grabbed && panned && Game1.ticks - lastTick < 10;
    public override int Interval => Lively ? 1 : 0;

    void Zoom(int to)
    {
        to = Math.Clamp(to, 0, Steps.Length - 1);
        if (to == step) return;
        step = to;
        zoomFrom = shown;
        zoomed = 0f;
        glide = Vector2.Zero;
        if (step == 0) look = null;
        Game1.playSound("drumkit6");
        S.Redraw();
    }

    /// <summary>Minus and plus, with the game's own zoom signs. The middle goes back to the whole map.</summary>
    public void DrawZoom(SpriteBatch b, Rectangle r)
    {
        Ui.Shade(b, r);
        Ui.Card(b, r);
        Ui.Cursor(b, new Rectangle(177, 345, 7, 8), r.X + 28, r.Y + 16, 5, Color.White * (step > 0 ? 1f : 0.35f));
        Ui.Cursor(b, new Rectangle(184, 345, 7, 8), r.Right - 63, r.Y + 16, 5, Color.White * (step < Steps.Length - 1 ? 1f : 0.35f));
        Ui.Centered(b, FormattableString.Invariant($"{Steps[step]:0.#}x"), new Rectangle(r.X + 90, r.Y, r.Width - 180, r.Height));
        S.Hot(new Rectangle(r.X + 90, r.Y, r.Width - 180, r.Height), () => Zoom(0), glow: false);
        S.Hot(new Rectangle(r.X, r.Y, 90, r.Height), () => Zoom(step - 1));
        S.Hot(new Rectangle(r.Right - 90, r.Y, 90, r.Height), () => Zoom(step + 1));
    }

    /// <summary>Zoomed in, a finger on the map moves it; one that stays put is a tap.</summary>
    public override bool Touch(TouchKind kind, int x, int y)
    {
        switch (kind)
        {
            case TouchKind.Down:
                grabbed = Zoomed && window.Contains(x, y);
                panned = false;
                grabbedAt = new Point(x, y);
                placeAt = place;
                glide = Vector2.Zero;
                lastAt = grabbedAt;
                lastTick = Game1.ticks;
                return grabbed;
            case TouchKind.Move when grabbed:
                int dx = x - grabbedAt.X, dy = y - grabbedAt.Y;
                if (!panned && Math.Abs(dx) + Math.Abs(dy) <= 18) break;
                panned = true;
                LookFrom(placeAt + new Vector2(dx, dy));
                float ticks = Math.Max(1, Game1.ticks - lastTick);
                glide = Vector2.Lerp(glide, new Vector2(x - lastAt.X, y - lastAt.Y) / ticks, 0.5f);
                lastAt = new Point(x, y);
                lastTick = Game1.ticks;
                break;
            case TouchKind.Up when grabbed && !panned:
                string name = faces.LastOrDefault(f => f.area.Contains(x, y)).name;
                if (name != null) Game1.playSound("smallSelect");
                pick = name;
                grabbed = false;
                break;
            default:
                // Let go while moving, it glides on; let go after a rest, it stays.
                if (kind != TouchKind.Up || !panned || glide.Length() < 2f || Game1.ticks - lastTick >= 6) glide = Vector2.Zero;
                grabbed = false;
                break;
        }
        return true;
    }

    /// <summary>Puts the map's corner there, as far as its edges allow.</summary>
    void LookFrom(Vector2 corner)
    {
        var at = Inside(corner, whole.Size.ToVector2());
        look = new Vector2((window.Center.X - at.X) / whole.Width, (window.Center.Y - at.Y) / whole.Height);
        place = at;
    }

    /// <summary>Keeps the map's edges outside the window, so there's never an empty strip.</summary>
    Vector2 Inside(Vector2 at, Vector2 size) => new(
        size.X <= window.Width ? window.X + (window.Width - size.X) / 2f : Math.Clamp(at.X, window.Right - size.X, window.X),
        size.Y <= window.Height ? window.Y + (window.Height - size.Y) / 2f : Math.Clamp(at.Y, window.Bottom - size.Y, window.Y));

    // ---------- who is where ----------

    public void Forget() { step = 0; shown = zoomFrom = zoomed = 1f; glide = Vector2.Zero; look = null; smooth.Forget(); faces.Clear(); found.Clear(); pick = null; me = null; foundAt = -999; region = null; }

    /// <summary>Opens the map with one villager marked.</summary>
    public void Show(NPC npc) { pick = npc.Name; look = null; glide = Vector2.Zero; foundAt = -999; S.Open("Map"); }

    public override void Opened() { foundAt = -999; glide = Vector2.Zero; grabbed = false; }

    // Everyone's position is looked up once a second; walking every location is the dearest thing on this page.
    public override void Tick()
    {
        if (zoomed < 1f)
        {
            // Starts and ends gently, and grows by an even share each tick in between.
            zoomed = Math.Min(1f, zoomed + 1f / 18f);
            shown = zoomed >= 1f ? Steps[step] : zoomFrom * MathF.Pow(Steps[step] / zoomFrom, MathHelper.SmoothStep(0f, 1f, zoomed));
            // Each picture shows one drawing late, so the last one is asked for by itself.
            if (zoomed >= 1f) S.Redraw();
        }
        if (!grabbed && glide != Vector2.Zero)
        {
            var before = place;
            LookFrom(place + glide);
            glide *= 0.93f;
            if (glide.Length() < 0.5f || place == before) { glide = Vector2.Zero; S.Redraw(); }
        }
        if (Game1.ticks - foundAt < 60 && Game1.ticks >= foundAt) return;
        foundAt = Game1.ticks;
        found.Clear();
        me = At(Game1.currentLocation, Game1.player.TilePoint);
        foreach (var n in PeoplePage.Known())
            if (At(n.currentLocation, n.TilePoint) is MapAreaPositionWithContext p) found.Add((n, p));
    }

    public static MapAreaPositionWithContext? At(GameLocation loc, Point tile)
    {
        if (loc == null) return null;
        try { return WorldMapManager.GetPositionData(loc, new Point(Math.Max(0, tile.X), Math.Max(0, tile.Y))); }
        catch (Exception) { return null; }
    }

    public override void Key(ref HashCode h)
    {
        h.Add(pick);
        h.Add(smooth.Ready);
        if (me is MapAreaPositionWithContext m) h.Add(m.GetMapPixelPosition());
        h.Add(Game1.currentLocation?.NameOrUniqueName);
        foreach (var (npc, at) in found) { h.Add(npc.Name); h.Add(at.GetMapPixelPosition()); }
    }

    MapRegion region;

    public override void Draw(SpriteBatch b, Rectangle r)
    {
        // Your own region, or the marked villager's when it's another one (the island).
        var picked = found.FirstOrDefault(f => f.npc.Name == pick);
        region = (pick != null && picked.npc != null ? picked.at.Data.Region : me?.Data.Region) ?? region ?? WorldMapManager.GetMapRegions().FirstOrDefault();
        if (region == null) { Ui.Text(b, "There's no map of this place.", r.X + 8, r.Y + 8, Ui.Faint); return; }
        var size = region.GetMapPixelBounds();
        int stripH = 104;
        parts.Clear();
        if (region.GetBaseTexture() is MapAreaTexture ground) parts.Add(ground);
        foreach (var area in region.GetAreas())
            foreach (var t in area.GetTextures()) if (t.Texture != null) parts.Add(t);
        Texture2D picture = null;
        try { picture = smooth.Of(b.GraphicsDevice, region, parts, S.Quality < 1f ? 2 : 4); }
        catch (Exception ex) { S.Monitor.LogOnce($"Couldn't smooth the map, so it's drawn as it is: {ex}", StardewModdingAPI.LogLevel.Warn); }
        // Drawn as it is, whole steps of the map's own pixels keep it sharp.
        float k = Math.Min(r.Width / (float)size.Width, (r.Height - stripH) / (float)size.Height);
        float Whole(float scale) => picture == null && !smooth.Working && scale >= 0.5f ? MathF.Floor(scale * 4f) / 4f : scale;
        k = Whole(k);
        int fitH = (int)(size.Height * k);
        k = shown == Steps[step] ? Whole(k * shown) : k * shown;
        int w = (int)(size.Width * k), h = (int)(size.Height * k);
        // Areas and positions are given at the game's own map size, four screen pixels to one of the map's.
        float at4 = k / 4f;
        // The window grows with the map until it fills the page; from there on the map moves behind it.
        int seenW = Math.Min(w, r.Width), seenH = Math.Min(h, Math.Max(fitH, r.Height - stripH - 12));
        window = new Rectangle(r.X + (r.Width - seenW) / 2, r.Y + Math.Max(0, (r.Height - stripH - 12 - seenH) / 2), seenW, seenH);
        var spot = pick != null && picked.npc != null ? picked.at : me;
        var middle = look ?? (spot is MapAreaPositionWithContext s0 && s0.Data.Region.Id == region.Id
            ? s0.GetMapPixelPosition() / 4f / new Vector2(size.Width, size.Height) : new Vector2(0.5f));
        place = Inside(new Vector2(window.Center.X - middle.X * w, window.Center.Y - middle.Y * h), new Vector2(w, h));
        var map = whole = new Rectangle((int)MathF.Round(place.X), (int)MathF.Round(place.Y), w, h);
        faces.Clear();

        Ui.Fill(b, new Rectangle(window.X - 8, window.Y - 8, seenW + 16, seenH + 16), Theme.Edge);
        Ui.Fill(b, new Rectangle(window.X - 4, window.Y - 4, seenW + 8, seenH + 8), Color.Lerp(Theme.Wood, Theme.Card, 0.4f));
        void Part(MapAreaTexture t)
        {
            var a = t.MapPixelArea;
            b.Draw(Theme.Map(t.Texture), new Rectangle(map.X + (int)(a.X * at4), map.Y + (int)(a.Y * at4), (int)(a.Width * at4), (int)(a.Height * at4)), t.SourceRect, Color.White);
        }
        if (picture != null)
            S.Raw(b, window, (matrix, cut) =>
            {
                b.GraphicsDevice.ScissorRectangle = cut;
                b.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.LinearClamp, null, Cut, null, matrix);
                b.Draw(picture, place, null, Color.White, 0f, Vector2.Zero, new Vector2(w / (float)picture.Width, h / (float)picture.Height), SpriteEffects.None, 0f);
                b.End();
            });
        S.Clip(b, window, () =>
        {
            if (picture == null) foreach (var t in parts) Part(t);

            S.Hot(window, () => pick = null, glow: false);
            // People standing together fan out, so every face can be seen and tapped.
            var taken = new Dictionary<Point, int>();
            Rectangle Place(MapAreaPositionWithContext p, int s)
            {
                var at = p.GetMapPixelPosition() * at4;
                var cell = new Point((int)at.X / 24, (int)at.Y / 24);
                taken.TryGetValue(cell, out int n);
                taken[cell] = n + 1;
                int x = map.X + (int)at.X - s / 2 + n % 4 * 36 , y = map.Y + (int)at.Y - s / 2 + n / 4 * 36;
                return new Rectangle(Math.Clamp(x, map.X, map.Right - s), Math.Clamp(y, map.Y, map.Bottom - s), s, s);
            }
            var others = found.Where(f => f.at.Data.Region.Id == region.Id && f.npc.Name != pick).ToList();
            foreach (var (npc, at) in others) Face(b, npc, Place(at, 48), false);
            if (me is MapAreaPositionWithContext m && m.Data.Region.Id == region.Id)
            {
                foreach (var farmer in Game1.getOnlineFarmers().OrderBy(f => f.IsLocalPlayer))
                    if ((farmer.IsLocalPlayer ? m : At(farmer.currentLocation, farmer.TilePoint)) is MapAreaPositionWithContext fp && fp.Data.Region.Id == region.Id)
                    {
                        var at = fp.GetMapPixelPosition() * at4;
                        try { farmer.FarmerRenderer.drawMiniPortrat(b, new Vector2(map.X + (int)at.X - 32, map.Y + (int)at.Y - 32), 0.00011f, 4f, 2, farmer); }
                        catch (Exception) { Ui.Fill(b, new Rectangle(map.X + (int)at.X - 8, map.Y + (int)at.Y - 8, 16, 16), Color.Red); }
                    }
            }
            if (picked.npc != null && picked.at.Data.Region.Id == region.Id) Face(b, picked.npc, Place(picked.at, 64), true);
        });

        // Who you tapped, or where you are.
        var strip = new Rectangle(r.X, r.Bottom - stripH + 8, r.Width, stripH - 8);
        Ui.Card(b, strip);
        if (pick != null && Game1.getCharacterFromName(pick) is NPC who)
        {
            Ui.Head(b, who, strip.X + 28, strip.Y + 16);
            Ui.Text(b, Ui.Fit(who.displayName, 260), strip.X + 110, strip.Y + 15);
            Ui.Text(b, Ui.Fit(PeoplePage.Place(who.currentLocation), 420, Ui.Small), strip.X + 112, strip.Y + 52, who.currentLocation == Game1.currentLocation ? Ui.Good : Ui.Faint, Ui.Small);
            S.Button(b, new Rectangle(strip.Right - 300, strip.Y + 10, 290, strip.Height - 20), "Hearts & gifts", () => S.PageAs<PeoplePage>("People").Show(who));
        }
        else
        {
            Ui.Text(b, Ui.Fit(PeoplePage.Place(Game1.currentLocation), strip.Width - 60), strip.X + 30, strip.Y + 15);
            Ui.Text(b, found.Count > 0 ? "Tap a face to see who it is." : "People you've met show up here.", strip.X + 32, strip.Y + 52, Ui.Faint, Ui.Small);
        }
    }

    void Face(SpriteBatch b, NPC npc, Rectangle r, bool big)
    {
        var back = r;
        back.Inflate(4, 4);
        if (big) { Ui.Fill(b, back, Theme.Tone(new Color(255, 230, 120))); Ui.Frame(b, back, Theme.Edge); }
        Ui.Head(b, npc, r.X, r.Y, r.Width / 16f);
        back.Inflate(6, 6);
        faces.Add((back, npc.Name));
        S.Hot(back, () => { pick = npc.Name; Game1.playSound("smallSelect"); }, glow: false);
    }
}
