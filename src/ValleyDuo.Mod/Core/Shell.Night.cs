using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Menus;

namespace ValleyDuo;

/// <summary>From going to bed until the next morning. The top screen fades through black several times on the way, and
/// this one goes dark and light again with it instead of jumping between a bright page and the night.</summary>
public sealed partial class Shell
{
    bool nightfall;
    IClickableMenu nightMenu;

    /// <summary>You just said yes to going to bed. The evening sky behind the question stays and goes dark; without this
    /// the page would flash up again first.</summary>
    bool GoingToBed => Game1.newDay && Game1.activeClickableMenu == null && current == choices;
    /// <summary>How much black lies over the picture: 0 none, 1 all of it.</summary>
    float veil;
    /// <summary>What <see cref="veil"/> loses per tick when nothing else sets the pace.</summary>
    const float Lift = 0.04f;

    /// <summary>One end-of-day menu closed and the next opens on the coming tick: keep the picture that's there.</summary>
    public static bool BetweenNightMenus => Context.IsWorldReady && Game1.showingEndOfNightStuff && Game1.activeClickableMenu == null && Game1.endOfNightMenus.Count > 0;

    /// <summary>The game is about to write the save. SMAPI sends no more ticks until that's done, so whatever is drawn
    /// now stays on the screen for that time.</summary>
    public bool Freezing => current == saving;

    void TickVeil(View before)
    {
        float was = veil;
        // Each level and the day's earnings come up out of the dark, instead of jumping into place.
        var menu = current == levelUp || current == shipped ? Game1.activeClickableMenu : null;
        bool newMenu = menu != null && menu != nightMenu;
        nightMenu = menu;
        if (!Context.IsWorldReady || current == saving) { nightfall &= Context.IsWorldReady; veil = 0f; }
        else
        {
            // A loaded farm fades in from the black loading screen.
            if (before == loading || newMenu) veil = 1f;
            if (Game1.newDay || Game1.showingEndOfNightStuff || Game1.farmEvent != null) nightfall = true;
            else if (!Game1.globalFade && !Game1.fadeToBlack) nightfall = false;

            float want = 0f;
            if (nightfall && current != shipped && current != levelUp && Game1.farmEvent == null)
                want = Game1.newDay ? Math.Clamp(Game1.fadeToBlackAlpha * 1.25f, 0f, 1f)
                    : Game1.globalFade && Game1.fadeIn ? Math.Clamp(Game1.fadeToBlackAlpha, 0f, 1f) : 1f;
            veil = want >= veil ? want : Math.Max(want, veil - Lift);
        }
        if (veil != was) Redraw();
    }

    // ---------- the sky ----------

    static readonly Rectangle RainCloud = new(643, 1142, 61, 53);

    /// <summary>The sky of the game's end-of-day screen, layer for layer: stars on a clear night, and three rows of
    /// clouds drifting at their own speeds after a rainy day. Always in the game's real colours, like the top screen.</summary>
    /// <param name="seen">How far it has faded in.</param>
    /// <param name="drift">How far the clouds have come; by default they follow the clock.</param>
    public void NightSky(SpriteBatch b, float seen = 1f, float? drift = null)
    {
        bool rain = Context.IsWorldReady && Game1.wasRainingYesterday;
        Ui.Fill(b, new Rectangle(0, 0, W, H), Color.Black);
        NightLayers(b, seen, rain, rain && Utility.isGreenRainDay(Game1.dayOfMonth - 1, Game1.season), Context.IsWorldReady && Game1.dayOfMonth == 28,
            drift ?? (float)(Game1.currentGameTime.TotalGameTime.TotalMilliseconds * 0.03 % 48800));
    }

    /// <summary>The same sky over the day's, as far as it has got dark.</summary>
    void Evening(SpriteBatch b, float night, bool wet, float drift) => NightLayers(b, night, wet, wet && Game1.isGreenRain, false, drift);

    void NightLayers(SpriteBatch b, float seen, bool rain, bool green, bool moon, float x0) => Theme.Untouched(() =>
    {
        var c = Game1.mouseCursors;
        var full = new Rectangle(0, 0, W, H);
        bool winter = Game1.season == Season.Winter;

        void Sky(bool leaf, Color tint)
        {
            var strip = leaf ? Theme.GreenDusk : Theme.Dusk;
            if (strip == null || strip.IsDisposed) { b.Draw(c, full, new Rectangle(leaf ? 640 : 639, 858, 1, 184), tint); return; }
            // Stretched this far its steps show as stripes, unless they're smoothed.
            b.End();
            b.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.LinearClamp, null, null, null, matrix);
            try { b.Draw(strip, full, tint); }
            finally { b.End(); Begin(b); }
        }
        void Clouds(float x, int y, Color tint)
        {
            const int step = 244;
            for (float at = x % step - step; at < W; at += step) b.Draw(c, new Vector2(at, y), RainCloud, tint * seen, 0f, Vector2.Zero, 4f, SpriteEffects.None, 0f);
        }
        void Hills(int up, int rows, Color tint, SpriteEffects flip)
        {
            for (int x = 0; x < W; x += 639 * 4) b.Draw(c, new Vector2(x, H - up), new Rectangle(0, winter ? 1034 : 737, 639, rows), tint, 0f, Vector2.Zero, 4f, flip, 0f);
        }

        if (rain)
        {
            Sky(green, (winter ? Color.LightSlateGray : green ? Color.LightGreen : Color.SlateGray) * seen);
            if (green) Sky(true, Color.DimGray * 0.8f * seen);
            Clouds(x0 / 2f, 32, Color.DarkSlateGray);
        }
        else
        {
            Sky(false, Color.White * seen);
            for (int x = 0; x < W; x += 639 * 4) b.Draw(c, new Vector2(x, 0), new Rectangle(0, 1453, 639, 195), Color.White * seen, 0f, Vector2.Zero, 4f, SpriteEffects.None, 0f);
            if (moon) b.Draw(c, new Vector2(W - 176, 4), new Rectangle(642, 835, 43, 43), Color.White * seen, 0f, Vector2.Zero, 4f, SpriteEffects.None, 0f);
        }
        var (far, near) = winter ? (Color.White * 0.25f, Color.White * 0.5f) : rain ? (new Color(30, 62, 50), new Color(30, 62, 50)) : (new Color(0, 20, 40), new Color(0, 32, 20));
        Hills(192, 48, far * Math.Max(0f, seen - (rain ? 0.5f : 0.35f)), SpriteEffects.FlipHorizontally);
        Hills(128, 32, near * seen, SpriteEffects.None);
        b.Draw(c, new Vector2(160, H - 104), new Rectangle(653, 880, 10, 10), Color.White * seen, 0f, Vector2.Zero, 4f, SpriteEffects.None, 0f);
        if (!rain) return;
        Clouds(x0, -32, Color.SlateGray * 0.85f);
        Clouds(x0 * 1.5f, -128, Color.LightSlateGray);
        if (green) Ui.Fill(b, full, Color.Green * 0.1f * seen);
    });

    /// <summary>The top screen's own small moving things: smoke from the chimney, birds, a shooting star.</summary>
    public void NightLife(SpriteBatch b, ShippingMenu menu)
    {
        int lower = H - Game1.uiViewport.Height;
        // What belongs to the sky keeps its distance from the top, what belongs to the hills from the bottom.
        bool Low(TemporaryAnimatedSprite sprite) => sprite.position.Y > Game1.uiViewport.Height / 2;
        foreach (var sprite in menu.animations) if (!Low(sprite)) sprite.draw(b, localPosition: true);
        Moved(b, 0, lower, () => { foreach (var sprite in menu.animations) if (Low(sprite)) sprite.draw(b, localPosition: true); });
    }
}
