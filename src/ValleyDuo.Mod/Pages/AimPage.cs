using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Objects;

namespace ValleyDuo;

/// <summary>The world around you, zoomed in, for precise work: tap a tile to place or use what you're holding there.</summary>
public sealed class AimPage : View, IForget
{
    // World pixels at the panel's top-left in the last draw; maps taps back to tiles.
    xTile.Dimensions.Rectangle view;
    Rectangle box;
    const float Zoom = 1.5f;
    Vector2? target;
    Vector2 lastAt;
    int busyUntil;

    public void Forget() => target = null;
    public override void Opened() => target = null;

    // Smooth while you move or work, slower once you stand still.
    public override int Interval => Game1.ticks < busyUntil ? 2 : 6;

    public override void Tick()
    {
        var p = Game1.player;
        if (p.isMoving() || p.UsingTool || p.Position != lastAt) busyUntil = Game1.ticks + 45;
        lastAt = p.Position;
    }

    public override void Draw(SpriteBatch b, Rectangle r)
    {
        var loc = Game1.currentLocation;
        if (loc?.map == null) return;
        r.Inflate(8, 8);
        box = r;
        S.Raw(b, r, (matrix, scissor) => World(b.GraphicsDevice, loc, r, matrix, scissor));

        // A light grid, then the tile you picked.
        float tile = 64 * Zoom;
        for (float x = r.X - Mod(view.X) * Zoom; x < r.Right; x += tile) if (x >= r.X) { Ui.Fill(b, new Rectangle((int)x, r.Y, 1, r.Height), Color.Black * 0.35f); Ui.Fill(b, new Rectangle((int)x + 1, r.Y, 1, r.Height), Color.White * 0.22f); }
        for (float y = r.Y - Mod(view.Y) * Zoom; y < r.Bottom; y += tile) if (y >= r.Y) { Ui.Fill(b, new Rectangle(r.X, (int)y, r.Width, 1), Color.Black * 0.35f); Ui.Fill(b, new Rectangle(r.X, (int)y + 1, r.Width, 1), Color.White * 0.22f); }
        var held = Game1.player.ActiveObject;
        if (target is Vector2 t)
        {
            var hf = held as Furniture;
            var area = new Rectangle((int)(r.X + (t.X * 64 - view.X) * Zoom), (int)(r.Y + (t.Y * 64 - view.Y) * Zoom), (int)tile * (hf?.getTilesWide() ?? 1), (int)tile * (hf?.getTilesHigh() ?? 1));
            area = Rectangle.Intersect(area, r);
            var c = held != null && held.isPlaceable() ? Utility.playerCanPlaceItemHere(loc, held, (int)t.X * 64 + 32, (int)t.Y * 64 + 32, Game1.player) ? Color.Lime : Color.Red : Color.Yellow;
            if (area.Width > 0 && area.Height > 0) { Ui.Fill(b, area, c * 0.25f); Ui.Frame(b, area, c); }
        }
        S.Hot(r, null, glow: false);
        if (held is Furniture { rotations.Value: > 1 } f)
            S.Button(b, new Rectangle(r.Right - 220, r.Bottom - 92, 208, 80), "Rotate", () => { f.rotate(); Game1.playSound("dwop"); });
    }

    // Tools only swing where the finger lets go, so a swipe can still be told apart before anything happens.
    public override bool SharesSwipes => true;

    public override bool Touch(TouchKind kind, int x, int y)
    {
        if (kind == TouchKind.Cancel) { if (pressing) target = null; pressing = false; return true; }
        if (!box.Contains(x, y)) return kind != TouchKind.Down && pressing && Done(kind);
        if (Game1.player.ActiveObject is Furniture { rotations.Value: > 1 } && x > box.Right - 220 && y > box.Bottom - 92 && !pressing) return false;
        if (!S.Free) return false;
        if (kind == TouchKind.Up) { if (pressing) { pressing = false; Use(target ?? TileAt(x, y)); } return true; }
        // Slide to line it up; it happens where you let go. A quick slide sideways turns the page instead.
        pressing = true;
        target = TileAt(x, y);
        return true;
    }

    bool pressing;
    bool Done(TouchKind kind) { if (kind is TouchKind.Up or TouchKind.Cancel) pressing = false; return true; }
    Vector2 TileAt(int x, int y) => new((int)Math.Floor(((x - box.X) / Zoom + view.X) / 64), (int)Math.Floor(((y - box.Y) / Zoom + view.Y) / 64));
    static int Mod(int a) => (a % 64 + 64) % 64;

    void Use(Vector2 tile)
    {
        var p = Game1.player;
        var loc = Game1.currentLocation;
        if (!S.CanAct()) return;
        int px = (int)tile.X * 64 + 32, py = (int)tile.Y * 64 + 32;
        if (p.ActiveObject is { } held && held.isPlaceable()) { Utility.tryToPlaceItem(loc, held, px, py); return; }
        if (loc.GetFurnitureAt(tile) is Furniture placed && placed.rotations.Value > 1) { RotatePlaced(loc, placed); return; }
        if (p.CurrentTool == null) return;
        // Tools hit the tile you face, so turn toward the target first, like the pad would.
        p.FacingDirection = p.getGeneralDirectionTowards(new Vector2(px, py));
        p.BeginUsingTool();
    }

    /// <summary>Turns placed furniture to its next rotation that still fits; leaves it alone if none does.</summary>
    static void RotatePlaced(GameLocation loc, Furniture f)
    {
        if (!f.canBeRemoved(Game1.player)) return;
        int start = f.currentRotation.Value;
        bool fits = false;
        loc.furniture.Remove(f);
        try
        {
            do
            {
                f.rotate();
                if (f.currentRotation.Value == start) break;
                fits = f.canBePlacedHere(loc, f.TileLocation);
            } while (!fits);
        }
        finally { loc.furniture.Add(f); }
        Game1.playSound(fits ? "dwop" : "cancel");
    }

    // ---------- drawing the world ----------

    static readonly RasterizerState Clipped = new() { ScissorTestEnable = true, CullMode = CullMode.None };

    /// <summary>Uses the game's own map and object code, with its view pointed at this panel for the duration.</summary>
    void World(GraphicsDevice gd, GameLocation loc, Rectangle r, Matrix matrix, Rectangle scissor)
    {
        Theme.Untouched(() => WorldAsItIs(gd, loc, r, matrix, scissor));
    }

    void WorldAsItIs(GraphicsDevice gd, GameLocation loc, Rectangle r, Matrix matrix, Rectangle scissor)
    {
        var p = Game1.player.StandingPixel;
        int w0 = (int)Math.Ceiling(r.Width / Zoom), h0 = (int)Math.Ceiling(r.Height / Zoom);
        view = new xTile.Dimensions.Rectangle(p.X - w0 / 2, p.Y - h0 / 2, w0, h0);
        var old = Game1.viewport;
        var scale = Matrix.CreateScale(Zoom) * Matrix.CreateTranslation(r.X, r.Y, 0) * matrix;
        // Some game draws (a swinging tool) use Game1.spriteBatch directly, so the world is drawn with it; it's idle between frames.
        var w = Game1.spriteBatch;
        var zero = xTile.Dimensions.Location.Origin;
        void Pass(SpriteSortMode sort, Action draw, BlendState blend = null, SamplerState sampler = null)
        {
            gd.ScissorRectangle = scissor;
            w.Begin(sort, blend ?? BlendState.AlphaBlend, sampler ?? SamplerState.PointClamp, null, Clipped, null, scale);
            try { draw(); } finally { w.End(); }
        }
        try
        {
            Game1.viewport = view;
            Game1.mapDisplayDevice.BeginScene(w);
            Pass(SpriteSortMode.Deferred, () =>
            {
                w.Draw(Game1.staminaRect, new Rectangle(0, 0, w0, h0), Color.Black);
                foreach (var l in loc.backgroundLayers) l.Key.Draw(Game1.mapDisplayDevice, view, zero, false, 4, -1f);
            });
            Pass(SpriteSortMode.FrontToBack, () => loc.drawFloorDecorations(w));
            Pass(SpriteSortMode.Deferred, () =>
            {
                for (int j = 0; j < loc.buildingLayers.Count; j++)
                    loc.buildingLayers[j].Key.Draw(Game1.mapDisplayDevice, view, zero, false, 4, loc.buildingLayers.Count > 1 ? 0.1f * j / (loc.buildingLayers.Count - 1) : 0f);
            });
            Pass(SpriteSortMode.FrontToBack, () =>
            {
                loc.draw(w);
                for (int k = 0; k < loc.frontLayers.Count; k++)
                    loc.frontLayers[k].Key.Draw(Game1.mapDisplayDevice, view, zero, false, 4, 64f + (loc.frontLayers.Count > 1 ? 0.1f * k / (loc.frontLayers.Count - 1) : 0f));
                loc.drawAboveFrontLayer(w);
            });
            foreach (var l in loc.alwaysFrontLayers) Pass(SpriteSortMode.Texture, () => l.Key.Draw(Game1.mapDisplayDevice, view, zero, false, 4, -1f));
            Lighting(w, loc, old, Pass);
        }
        catch (Exception ex) { S.Monitor.LogOnce($"The Aim page couldn't draw {loc.Name}: {ex}", LogLevel.Error); }
        finally
        {
            Game1.viewport = old;
            Game1.mapDisplayDevice.BeginScene(Game1.spriteBatch);
        }
    }

    /// <summary>Lays the matching part of the game's last light map over the view, so night, caves and lamps look the same as on top.</summary>
    void Lighting(SpriteBatch w, GameLocation loc, xTile.Dimensions.Rectangle top, Action<SpriteSortMode, Action, BlendState, SamplerState> pass)
    {
        if (!Game1.drawLighting || Game1.lightmap == null) return;
        float zoom = Game1.options.zoomLevel, scale = Game1.options.lightingQuality / 2f;
        if (Game1.game1.useUnscaledLighting) scale /= zoom;
        float k = zoom / scale;
        var src = new Rectangle((int)((view.X - top.X) * k), (int)((view.Y - top.Y) * k), (int)(view.Width * k), (int)(view.Height * k));
        var blend = S.Helper.Reflection.GetField<BlendState>(Game1.game1, "lightingBlend").GetValue();
        pass(SpriteSortMode.Deferred, () =>
        {
            w.Draw(Game1.lightmap, new Rectangle(0, 0, view.Width, view.Height), src, Color.White);
            if (loc.IsOutdoors && loc.IsRainingHere()) w.Draw(Game1.lightingRect, new Rectangle(0, 0, view.Width, view.Height), Color.OrangeRed * 0.45f);
        }, blend, SamplerState.LinearClamp);
    }
}
