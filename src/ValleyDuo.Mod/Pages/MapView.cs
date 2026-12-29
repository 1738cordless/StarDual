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

    public void Forget() { found.Clear(); pick = null; me = null; foundAt = -999; region = null; }

    /// <summary>Opens the map with one villager marked.</summary>
    public void Show(NPC npc) { pick = npc.Name; foundAt = -999; S.Open("Map"); }

    public override void Opened() => foundAt = -999;

    // Everyone's position is looked up once a second; walking every location is the dearest thing on this page.
    public override void Tick()
    {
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
        // Whole steps of the map's own pixels keep it sharp.
        float k = Math.Min(r.Width / (float)size.Width, (r.Height - stripH) / (float)size.Height);
        k = k >= 0.5f ? MathF.Floor(k * 4f) / 4f : k;
        int w = (int)(size.Width * k), h = (int)(size.Height * k);
        // Areas and positions are given at the game's own map size, four screen pixels to one of the map's.
        float at4 = k / 4f;
        var map = new Rectangle(r.X + (r.Width - w) / 2, r.Y + Math.Max(0, (r.Height - stripH - 12 - h) / 2), w, h);

        Ui.Fill(b, new Rectangle(map.X - 8, map.Y - 8, w + 16, h + 16), Theme.Edge);
        Ui.Fill(b, new Rectangle(map.X - 4, map.Y - 4, w + 8, h + 8), Color.Lerp(Theme.Wood, Theme.Card, 0.4f));
        void Part(MapAreaTexture t)
        {
            var a = t.MapPixelArea;
            b.Draw(Theme.Map(t.Texture), new Rectangle(map.X + (int)(a.X * at4), map.Y + (int)(a.Y * at4), (int)(a.Width * at4), (int)(a.Height * at4)), t.SourceRect, Color.White);
        }
        if (region.GetBaseTexture() is MapAreaTexture whole) Part(whole);
        foreach (var area in region.GetAreas())
            foreach (var t in area.GetTextures()) Part(t);

        S.Hot(map, () => pick = null, glow: false);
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
        S.Hot(back, () => { pick = npc.Name; Game1.playSound("smallSelect"); }, glow: false);
    }
}
