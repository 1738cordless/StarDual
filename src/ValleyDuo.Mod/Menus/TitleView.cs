using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Menus;

namespace ValleyDuo;

/// <summary>The title screen, as Thor Dual Screen does it: the same sky moving in step with the top screen, with New,
/// Load, Co-op and Exit down here and just the logo up there. Your saves are a list you can tap.</summary>
public sealed class TitleView : View
{
    static readonly string[] Names = { "New", "Load", "Co-op", "Exit" };
    static TitleMenu Title => Game1.activeClickableMenu as TitleMenu;

    // Clouds drift and the camera pans all the time here.
    public override bool Full => true;
    public override int Interval => 2;

    int shown;
    readonly int[] shownAt = new int[4];
    readonly List<ClickableTextureComponent> hidden = new();
    readonly Scroll saves = new();

    static List<ClickableTextureComponent> Buttons(TitleMenu tm) => tm.buttons.Where(c => Names.Contains(c.name)).Take(4).ToList();

    /// <summary>The title is done animating in and takes clicks: the same checks the game uses.</summary>
    static bool Ready(TitleMenu tm) => tm.titleInPosition && tm.logoFadeTimer <= 0 && tm.fadeFromWhiteTimer <= 0;
    /// <summary>The only skip the game has: a click while the camera rises.</summary>
    static bool CanSkip(TitleMenu tm) => tm.logoFadeTimer <= 0 && tm.fadeFromWhiteTimer <= 0 && !tm.titleInPosition && tm.logoSwipeTimer == 0f;

    public override void Tick()
    {
        if (Title is not TitleMenu tm) return;
        if (!S.Config.TitleOnSecondScreen) { ShowTopButtons(); return; }
        var buttons = Buttons(tm);
        foreach (var c in buttons) { if (c.visible) c.visible = false; if (!hidden.Contains(c)) hidden.Add(c); }
        if (TitleMenu.subMenu != null || !Ready(tm)) { if (!Ready(tm)) shown = 0; return; }
        // One button every fifth of a second, in time with the game's own count and sound.
        if (shown >= buttons.Count || shown > 0 && Game1.ticks - shownAt[shown - 1] < 12) return;
        bool counting = tm.buttonsToShow < 4;
        if (counting && shown >= tm.buttonsToShow) return;
        shownAt[shown++] = Game1.ticks;
        if (!counting) Game1.playSound("Cowboy_gunshot");
    }

    /// <summary>Gives the top screen its buttons back, for when this screen goes away.</summary>
    public void ShowTopButtons()
    {
        foreach (var c in hidden) c.visible = true;
        hidden.Clear();
    }

    public override void Draw(SpriteBatch b, Rectangle r)
    {
        if (Title is not TitleMenu tm) { Ui.Fill(b, r, Color.Black); return; }
        Background(b, tm, r.Width, r.Height);
        if (!S.Config.TitleOnSecondScreen) return;
        switch (TitleMenu.subMenu)
        {
            case null when !Ready(tm):
                if (CanSkip(tm)) SkipHint(b, r);
                break;
            case null:
                DrawButtons(b, r, tm);
                break;
            case CoopMenu:
                OnTop(b, r, tm);
                break;
            case LoadGameMenu lm when lm.IsDoingTask():
                Big.Waiting(b, "Loading", r.Center.X, r.Center.Y);
                break;
            case LoadGameMenu lm:
                DrawSaves(b, r, tm, lm);
                break;
            default:
                // Making a farmer and other mods' settings have text boxes and pickers; those stay on top.
                OnTop(b, r, tm);
                break;
        }
    }

    void DrawButtons(SpriteBatch b, Rectangle r, TitleMenu tm)
    {
        var buttons = Buttons(tm);
        float k = Math.Clamp(MathF.Floor(Math.Min((r.Width - 90) / 148f, (r.Height - 90) / 116f)), 3f, 6f);
        int gap = 36, w = (int)(74 * k), h = (int)(58 * k), x0 = (r.Width - w * 2 - gap) / 2, y0 = (r.Height - h * 2 - gap) / 2;
        for (int i = 0; i < Math.Min(shown, buttons.Count); i++)
        {
            // Pops in: a quarter bigger, settling over a fifth of a second.
            float t = Math.Clamp((Game1.ticks - shownAt[i]) / 12f, 0f, 1f), pop = 1f + 0.25f * (1f - t) * (1f - t);
            var c = buttons[i];
            var at = new Rectangle(x0 + i % 2 * (w + gap), y0 + i / 2 * (h + gap), w, h);
            b.Draw(tm.titleButtonsTexture, at.Center.ToVector2(), c.sourceRect, Color.White, 0f, new Vector2(c.sourceRect.Width / 2f, c.sourceRect.Height / 2f), k * pop, SpriteEffects.None, 0f);
            S.Hot(at, () =>
            {
                if (Title != tm || TitleMenu.subMenu != null) return;
                // Its copy on top is hidden, and hidden buttons ignore clicks: show it just for this one.
                c.visible = true;
                try { tm.receiveLeftClick(c.bounds.Center.X, c.bounds.Center.Y); } finally { c.visible = false; }
            }, glow: false);
        }
    }

    void DrawSaves(SpriteBatch b, Rectangle r, TitleMenu tm, LoadGameMenu lm)
    {
        var slots = lm.MenuSlots;
        const int rowH = 190, backH = 104;
        int w = Math.Min(1160, r.Width - 40), x = (r.Width - w) / 2;
        if (slots.Count == 0)
        {
            Ui.Card(b, new Rectangle(x, 24, w, 120));
            Ui.Centered(b, "No saves yet.", new Rectangle(x, 24, w, 120), Ui.Faint);
        }
        var view = new Rectangle(x, 16, w, r.Height - backH - 40);
        S.List(b, saves, view, slots.Count * rowH, off =>
        {
            for (int i = 0; i < slots.Count; i++)
            {
                int k = i;
                var row = new Rectangle(view.X, view.Y + i * rowH - off, w, rowH - 12);
                if (!S.Visible(row)) continue;
                Ui.Card(b, row);
                if (slots[i] is LoadGameMenu.SaveFileSlot { Farmer: Farmer f }) DrawFarmer(b, row, f);
                S.Hot(row, () => Load(tm, lm, k));
            }
        });
        Back(b, r, tm);
    }

    void DrawFarmer(SpriteBatch b, Rectangle row, Farmer f)
    {
        // Layers of a farmer need sorting by depth.
        S.Scaled(b, 1f, () =>
        {
            FarmerRenderer.isDrawingForUI = true;
            try { f.FarmerRenderer.draw(b, new FarmerSprite.AnimationFrame(0, 0, false, false), 0, new Rectangle(0, 0, 16, 32), new Vector2(row.X + 40, row.Y + 22), Vector2.Zero, 0.8f, 2, Color.White, 0f, 1f, f); }
            finally { FarmerRenderer.isDrawingForUI = false; }
        }, SpriteSortMode.FrontToBack);
        int half = (row.Width - 200) / 2;
        Ui.Text(b, Ui.Fit(f.Name, half), row.X + 136, row.Y + 36);
        Ui.Right(b, Ui.Fit(f.farmName.Value + " Farm", half), row.Right - 36, row.Y + 36, Ui.Faint);
        string date = f.dayOfMonthForSaveGame.HasValue && f.seasonForSaveGame.HasValue && f.yearForSaveGame.HasValue
            ? Utility.getDateStringFor(f.dayOfMonthForSaveGame.Value, f.seasonForSaveGame.Value, f.yearForSaveGame.Value) : f.dateStringForSaveGame;
        Ui.Text(b, Ui.Fit(date, half), row.X + 136, row.Y + 98, Ui.Faint);
        string money = Utility.getNumberWithCommas(f.Money);
        Ui.Right(b, money, row.Right - 36, row.Y + 98);
        Ui.Cursor(b, Ui.Coin, row.Right - 36 - Ui.Size(money).X - 46, row.Y + 104);
    }

    /// <summary>Scrolls the top list to that save and clicks it, so the game (or a mod that changed its list) does the loading.</summary>
    static void Load(TitleMenu tm, LoadGameMenu lm, int i)
    {
        if (TitleMenu.subMenu != lm || lm.IsDoingTask() || i >= lm.MenuSlots.Count) return;
        int first = Math.Clamp(i, 0, Math.Max(0, lm.MenuSlots.Count - LoadGameMenu.itemsPerPage));
        lm.currentItemIndex = first;
        if (i - first < lm.slotButtons.Count) { var c = lm.slotButtons[i - first].bounds.Center; tm.receiveLeftClick(c.X, c.Y); }
    }

    void OnTop(SpriteBatch b, Rectangle r, TitleMenu tm)
    {
        const string text = "Continue on the top screen";
        int w = (int)Ui.Size(text).X + 120;
        var c = new Rectangle((r.Width - w) / 2, r.Height / 2 - 70, w, 140);
        Ui.Card(b, c);
        Ui.Centered(b, text, c);
        Back(b, r, tm);
    }

    void Back(SpriteBatch b, Rectangle r, TitleMenu tm) => S.Button(b, new Rectangle(28, r.Height - 118, 280, 100), "Back", () =>
    {
        if (Title == tm && (TitleMenu.subMenu?.readyToClose() ?? false)) tm.backButtonPressed();
    }, icon: (sb, x, y) => Ui.Cursor(sb, Ui.ArrowLeft, x, y + 2));

    void SkipHint(SpriteBatch b, Rectangle r)
    {
        const string text = "Tap to skip";
        int w = (int)Ui.Size(text).X + 100, bob = (int)Math.Round(Math.Sin(Game1.ticks / 12.0) * 6);
        var c = new Rectangle((r.Width - w) / 2, r.Height / 2 - 52 + bob, w, 104);
        Ui.Card(b, c);
        Ui.Centered(b, text, c, Ui.Ink * (0.75f + 0.25f * (float)Math.Sin(Game1.ticks / 8.0)));
        S.Hot(r, () => { if (Title == tm() && CanSkip(tm())) tm().receiveLeftClick(Game1.uiViewport.Width / 2, Game1.uiViewport.Height / 2); }, glow: false);
        static TitleMenu tm() => Title;
    }

    /// <summary>The title's own background: the same layers with the same pan, and the night that falls when Load opens.</summary>
    void Background(SpriteBatch b, TitleMenu tm, int w, int h)
    {
        const float z = 4f;
        float vy = tm.viewportY, night = Math.Clamp(tm.globalXOffset / 1200f, 0f, 1f);
        var c = Game1.mouseCursors;
        var clouds = tm.cloudsTexture;
        void At(Texture2D tex, float x, float y, Rectangle src, float alpha = 1f, SpriteEffects flip = SpriteEffects.None) =>
            b.Draw(tex, new Vector2(x, y), src, Color.White * alpha, 0f, Vector2.Zero, z, flip, 0f);

        Ui.Fill(b, new Rectangle(0, 0, w, h), new Color(64, 136, 248));
        b.Draw(c, new Rectangle(0, (int)(-300 * z - vy * 0.66f), w, (int)(300 * z + h - 120 * z)), new Rectangle(703, 1912, 1, 264), Color.White);
        for (float x = -10; x < w; x += 638 * z) At(c, x, -360 * z - vy * 0.66f, new Rectangle(0, 1453, 638, 195), 1f - night);
        foreach (float x in S.Helper.Reflection.GetField<List<float>>(tm, "bigClouds").GetValue()) At(clouds, x, h - 250 * z - vy * 0.5f, new Rectangle(0, 0, 512, 337), tm.globalCloudAlpha);
        At(c, -30 * z, h - 158 * z - vy * 0.66f, new Rectangle(0, 886, 639, 148));
        At(c, 609 * z, h - 158 * z - vy * 0.66f, new Rectangle(0, 886, 640, 148));
        var small = S.Helper.Reflection.GetField<List<float>>(tm, "smallClouds").GetValue();
        for (int j = 0; j < small.Count; j++)
            At(clouds, small[j], h - 300 * z - j * 12 * z - vy * 0.5f, j % 3 == 0 ? new Rectangle(152, 447, 123, 55) : j % 3 == 1 ? new Rectangle(0, 471, 149, 66) : new Rectangle(410, 467, 63, 37), tm.globalCloudAlpha);
        At(c, 0, h - 148 * z - vy, new Rectangle(0, 737, 639, 148));
        At(c, 639 * z, h - 148 * z - vy, new Rectangle(0, 737, 640, 148));
        At(clouds, 0, h - 142 * z - vy * 2f, new Rectangle(0, 554, 165, 142));
        At(clouds, w - 122 * z, h - 153 * z - vy * 2f, new Rectangle(390, 543, 122, 153));

        if (night <= 0f) return;
        b.Draw(c, new Rectangle(0, 0, w, h), new Rectangle(702, 1912, 1, 264), Color.White * night);
        var flip = SpriteEffects.None;
        for (float y = 0; y < h; y += 195 * z)
        {
            for (float x = 0; x < w; x += 638 * z) At(c, x, y, new Rectangle(0, 1453, 638, 195), night, flip);
            flip = flip == SpriteEffects.None ? SpriteEffects.FlipHorizontally : SpriteEffects.None;
        }
    }
}
