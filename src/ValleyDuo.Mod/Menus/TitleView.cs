using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Menus;
using PadButtons = Microsoft.Xna.Framework.Input.Buttons;

namespace ValleyDuo;

/// <summary>The title screen, as Thor Dual Screen does it: the same sky moving in step with the top screen, with New,
/// Load, Co-op and Exit down here and just the logo up there. Your saves are a list you can tap.
/// On the main start screen ONLY, the Left Joystick cleanly navigates New / Load / Co-op / Exit on the bottom screen
/// while the D-pad controls the top screen icons independently.</summary>
public sealed class TitleView : View
{
    static readonly string[] Names = { "New", "Load", "Co-op", "Exit" };
    static TitleMenu Title => Game1.activeClickableMenu as TitleMenu;

    static TitleView activeInstance;

    /// <summary>True ONLY on the main Start Screen while New/Load/Co-op/Exit are on the bottom screen.</summary>
    public static bool OwnsLeftStick { get; private set; }

    /// <summary>True while A should confirm the selected bottom-screen title button (or stay held until released).</summary>
    public static bool OwnsConfirmA { get; private set; }

    /// <summary>True while the bottom screen buttons have focus (vs D-pad focus on the top screen).</summary>
    public static bool IsBottomFocused => activeInstance != null && activeInstance.bottomFocused;

    /// <summary>True on the main Start Screen while the top-screen cursor is kept on that screen's own icons.</summary>
    public static bool OwnsTopCursor { get; private set; }

    /// <summary>True while the top-screen cursor should stay hidden on the Start Screen: during the intro, and for the
    /// moments it isn't on an icon (a finger is down). Any submenu gets the normal cursor back.</summary>
    public static bool HideTopCursor
        => activeInstance != null && Title is TitleMenu tm && TitleMenu.subMenu == null
            && (OwnsTopCursor ? !activeInstance.OnTopIcon(tm) : !Ready(tm) || activeInstance.bottomFocused);

    /// <summary>Internal re-entrancy guard so TitleView can read raw pad before HudPatches filters it.</summary>
    public static bool ReadingRawPad;

    public static void ClearPadOwnership()
    {
        OwnsLeftStick = false;
        OwnsConfirmA = false;
        OwnsTopCursor = false;
    }

    public static void NotifyDpadPressed()
    {
        if (activeInstance != null && activeInstance.bottomFocused)
        {
            activeInstance.bottomFocused = false;
            OwnsConfirmA = activeInstance.holdSuppressA;
            activeInstance.S?.Redraw();
        }
    }

    public static void HandleTitleStickButton(PadButtons b)
    {
        if (activeInstance == null || !OwnsLeftStick) return;
        int dir = b switch
        {
            PadButtons.LeftThumbstickLeft => 1,
            PadButtons.LeftThumbstickRight => 2,
            PadButtons.LeftThumbstickUp => 3,
            PadButtons.LeftThumbstickDown => 4,
            _ => 0
        };
        if (dir != 0 && Title is TitleMenu tm)
            activeInstance.MoveSelectionByDir(dir, Buttons(tm));
    }

    public static void ConfirmSelectedFromPatch(TitleMenu tm)
    {
        if (activeInstance == null || !OwnsLeftStick || !activeInstance.bottomFocused) return;
        var buttons = Buttons(tm);
        int visibleCount = Math.Min(activeInstance.shown, buttons.Count);
        if (activeInstance.selectedIndex >= 0 && activeInstance.selectedIndex < visibleCount)
        {
            activeInstance.holdSuppressA = true;
            OwnsConfirmA = true;
            activeInstance.prevA = true;
            ActivateButton(tm, buttons[activeInstance.selectedIndex]);
        }
    }

    // Clouds drift and the camera pans all the time here.
    public override bool Full => true;
    public override int Interval => 2;

    int shown;
    readonly int[] shownAt = new int[4];
    readonly List<ClickableTextureComponent> hidden = new();
    readonly Scroll saves = new();

    // Start-screen-only bottom joystick selection state (with hysteresis & snap-back protection)
    int selectedIndex;
    bool bottomFocused = true;
    bool prevA;
    bool holdSuppressA;
    int heldStickDir; // 0=none, 1=Left, 2=Right, 3=Up, 4=Down
    int lastStickTick;
    int lastNeutralTick;
    int lastReleasedDir;
    bool stickRepeated;
    bool centeredStartCursor;
    int topIconId = MuteId;

    static List<ClickableTextureComponent> Buttons(TitleMenu tm) => tm.buttons.Where(c => Names.Contains(c.name)).Take(4).ToList();

    /// <summary>The title is done animating in and takes clicks: the same checks the game uses.</summary>
    static bool Ready(TitleMenu tm) => tm.titleInPosition && tm.logoFadeTimer <= 0 && tm.fadeFromWhiteTimer <= 0;
    /// <summary>The only skip the game has: a click while the camera rises.</summary>
    static bool CanSkip(TitleMenu tm) => tm.logoFadeTimer <= 0 && tm.fadeFromWhiteTimer <= 0 && !tm.titleInPosition && tm.logoSwipeTimer == 0f;

    public override void Opened()
    {
        activeInstance = this;
        selectedIndex = 0;
        bottomFocused = true;
        heldStickDir = 0;
        lastReleasedDir = 0;
        stickRepeated = false;
        holdSuppressA = false;
        prevA = false;
        centeredStartCursor = false;
        topIconId = MuteId;
        ClearPadOwnership();
    }

    public override void Key(ref HashCode h)
    {
        h.Add(shown);
        h.Add(selectedIndex);
        h.Add(bottomFocused);
    }

    public override void Tick()
    {
        activeInstance = this;
        if (Title is not TitleMenu tm)
        {
            ClearPadOwnership();
            return;
        }

        // Prevent Android MonoGame's initial (0, 0) top-left cursor pin during the opening animation
        if (!centeredStartCursor && Game1.uiViewport.Width > 100 && Game1.uiViewport.Height > 100)
        {
            if (Game1.getMouseX() <= 2 && Game1.getMouseY() <= 2)
                Game1.setMousePosition(Game1.uiViewport.Width / 2, Game1.uiViewport.Height / 2);
            centeredStartCursor = true;
        }

        if (!S.Config.TitleOnSecondScreen)
        {
            ShowTopButtons();
            ClearPadOwnership();
            return;
        }

        var buttons = Buttons(tm);
        foreach (var c in buttons) { if (c.visible) c.visible = false; if (!hidden.Contains(c)) hidden.Add(c); }

        if (TitleMenu.subMenu == null && Ready(tm))
        {
            // One button every fifth of a second, in time with the game's own count and sound.
            if (shown < buttons.Count && (shown == 0 || Game1.ticks - shownAt[shown - 1] >= 12))
            {
                bool counting = tm.buttonsToShow < 4;
                if (!counting || shown < tm.buttonsToShow)
                {
                    shownAt[shown++] = Game1.ticks;
                    if (!counting) Game1.playSound("Cowboy_gunshot");
                }
            }
        }
        else if (!Ready(tm))
        {
            shown = 0;
            selectedIndex = 0;
            bottomFocused = true;
        }

        TickStartScreenController(tm, buttons);
    }

    static GamePadState ReadLiveHardwarePad()
    {
        // Read live MonoGame hardware GamePad directly (NEVER stale/filtered by SMAPI's cached SInputState!)
        var direct = GamePad.GetState(Game1.playerOneIndex);
        if (direct.IsConnected)
            return direct;

        for (int i = 0; i < 4; i++)
        {
            var p = GamePad.GetState((PlayerIndex)i);
            if (p.IsConnected) return p;
        }

        // Fallback to Stardew's InputState under raw guard
        ReadingRawPad = true;
        try { return Game1.input.GetGamePadState(); }
        finally { ReadingRawPad = false; }
    }

    void TickStartScreenController(TitleMenu tm, List<ClickableTextureComponent> buttons)
    {
        var pad = ReadLiveHardwarePad();

        bool aDown = pad.IsButtonDown(PadButtons.A);
        if (holdSuppressA && !aDown)
            holdSuppressA = false;

        int visibleCount = Math.Min(shown, buttons.Count);
        bool activeOnStart = TitleMenu.subMenu == null && Ready(tm) && visibleCount > 0;
        OwnsLeftStick = activeOnStart;
        // With snapping turned off in the game's options the cursor roams freely, so it is left alone.
        OwnsTopCursor = activeOnStart && Game1.options.snappyMenus && (pad.IsConnected || Game1.options.gamepadControls);
        if (OwnsTopCursor) KeepCursorOnIcon(tm);

        if (!activeOnStart)
        {
            OwnsConfirmA = holdSuppressA;
            heldStickDir = 0;
            stickRepeated = false;
            prevA = aDown;
            return;
        }

        if (selectedIndex >= visibleCount)
            selectedIndex = Math.Max(0, visibleCount - 1);

        // 1. D-Pad immediately hands focus to the Top Screen (Mute, Language, About, Mod Config, etc.)
        bool dpadPressed = pad.DPad.Up == ButtonState.Pressed
                        || pad.DPad.Down == ButtonState.Pressed
                        || pad.DPad.Left == ButtonState.Pressed
                        || pad.DPad.Right == ButtonState.Pressed;
        if (dpadPressed)
        {
            if (bottomFocused)
            {
                bottomFocused = false;
                S.Redraw();
            }
            heldStickDir = 0;
            stickRepeated = false;
            OwnsConfirmA = holdSuppressA;
            prevA = aDown;
            return;
        }

        // 2. Left Analog Stick controls New / Load / Co-op / Exit on the Bottom Screen (2x2 grid)
        var stick = pad.ThumbSticks.Left;
        float absX = MathF.Abs(stick.X);
        float absY = MathF.Abs(stick.Y);
        float mag = MathF.Max(absX, absY);

        int dir = 0;
        if (heldStickDir != 0)
        {
            // Release hysteresis: hold until stick drops below 0.34
            if (mag >= 0.34f)
            {
                if (absX > absY * 1.25f) dir = stick.X < 0f ? 1 : 2;
                else if (absY > absX * 1.25f) dir = stick.Y > 0f ? 3 : 4;
                else dir = heldStickDir;
            }
        }
        else if (mag >= 0.55f)
        {
            if (absX > absY * 1.25f) dir = stick.X < 0f ? 1 : 2;
            else if (absY > absX * 1.25f) dir = stick.Y > 0f ? 3 : 4;
        }
        else
        {
            // Also support digital LeftThumbstick* button flags if controller reports them
            if (pad.IsButtonDown(PadButtons.LeftThumbstickLeft)) dir = 1;
            else if (pad.IsButtonDown(PadButtons.LeftThumbstickRight)) dir = 2;
            else if (pad.IsButtonDown(PadButtons.LeftThumbstickUp)) dir = 3;
            else if (pad.IsButtonDown(PadButtons.LeftThumbstickDown)) dir = 4;
        }

        if (dir == 0)
        {
            if (heldStickDir != 0)
            {
                lastReleasedDir = heldStickDir;
                lastNeutralTick = Game1.ticks;
            }
            heldStickDir = 0;
            stickRepeated = false;
        }
        else
        {
            // Ignore opposite-axis Hall-effect snap-back within 8 ticks (~130ms) of release
            bool isSnapBack = heldStickDir == 0 && Game1.ticks - lastNeutralTick <= 8 && IsOppositeDir(dir, lastReleasedDir);
            if (!isSnapBack)
            {
                bool trigger = false;
                if (dir != heldStickDir)
                {
                    heldStickDir = dir;
                    lastStickTick = Game1.ticks;
                    stickRepeated = false;
                    trigger = true;
                }
                else
                {
                    int delay = stickRepeated ? 13 : 24;
                    if (Game1.ticks - lastStickTick >= delay)
                    {
                        lastStickTick = Game1.ticks;
                        stickRepeated = true;
                        trigger = true;
                    }
                }

                if (trigger)
                    MoveSelectionByDir(dir, buttons);
            }
        }

        // 3. Pressing A while bottom screen is focused activates New / Load / Co-op / Exit cleanly!
        if (bottomFocused && aDown && !prevA && selectedIndex >= 0 && selectedIndex < visibleCount)
        {
            holdSuppressA = true;
            OwnsConfirmA = true;
            prevA = true;
            ActivateButton(tm, buttons[selectedIndex]);
            return;
        }

        OwnsConfirmA = bottomFocused || holdSuppressA;
        prevA = aDown;
    }

    void MoveSelectionByDir(int dir, List<ClickableTextureComponent> buttons)
    {
        int visibleCount = Math.Min(shown, buttons.Count);
        if (visibleCount <= 0) return;

        bool wokeBottom = !bottomFocused;
        bottomFocused = true;

        int col = selectedIndex % 2;
        int row = selectedIndex / 2;
        switch (dir)
        {
            case 1: col = 0; break;
            case 2: col = 1; break;
            case 3: row = 0; break;
            case 4: row = 1; break;
        }

        int candidate = row * 2 + col;
        if (candidate >= visibleCount) candidate = selectedIndex;

        if (candidate != selectedIndex || wokeBottom)
        {
            selectedIndex = candidate;
            Game1.playSound("smallSelect");
            S.Redraw();
        }
    }

    // ---------- the cursor on the top screen ----------

    // The game's own IDs for what is on its title screen.
    const int MuteId = 81111, FirstTitleId = 81111, LastTitleId = 81119;

    /// <summary>The icons still on the top screen: the game's four in the corners and any another mod added, such as
    /// Generic Mod Config Menu's. The game would also stop at New, Load, Co-op and Exit, which are invisible up there.</summary>
    static List<ClickableComponent> TopIcons(TitleMenu tm)
    {
        var icons = new List<ClickableComponent>();
        void Add(ClickableComponent c)
        {
            if (c != null && c.visible && !icons.Any(i => i.myID == c.myID)) icons.Add(c);
        }
        Add(tm.muteMusicButton);
        Add(tm.windowedButton);
        Add(tm.languageButton);
        Add(tm.aboutButton);
        if (tm.allClickableComponents != null)
            foreach (var c in tm.allClickableComponents)
                if (c != null && c.myID >= 0 && c.myID is < FirstTitleId or > LastTitleId) Add(c);
        return icons;
    }

    static Point CursorSpot(ClickableComponent c) => new(c.bounds.Right - c.bounds.Width / 4, c.bounds.Bottom - c.bounds.Height / 4);

    static bool CursorAt(ClickableComponent c)
    {
        var spot = CursorSpot(c);
        return Math.Abs(Game1.getMouseX(ui_scale: true) - spot.X) <= 2 && Math.Abs(Game1.getMouseY(ui_scale: true) - spot.Y) <= 2;
    }

    ClickableComponent TopIcon(TitleMenu tm)
    {
        var icons = TopIcons(tm);
        return icons.FirstOrDefault(c => c.myID == topIconId) ?? icons.FirstOrDefault();
    }

    bool OnTopIcon(TitleMenu tm) => TopIcon(tm) is { } c && CursorAt(c);

    /// <summary>The game wants the cursor on New or Load whenever it opens or comes back to this screen. Those are hidden
    /// up there, so it stayed in the middle, and the right stick pushes it anywhere. This puts it back on its icon before
    /// the picture is drawn.</summary>
    void KeepCursorOnIcon(TitleMenu tm)
    {
        // The game may have picked an icon itself: About, after closing it.
        var snapped = tm.currentlySnappedComponent;
        if (snapped != null && TopIcons(tm).Any(c => c.myID == snapped.myID)) topIconId = snapped.myID;

        if (TopIcon(tm) is not { } icon) return;
        topIconId = icon.myID;
        tm.currentlySnappedComponent = icon;
        // A finger on the top screen is the mouse until it lets go.
        if (Game1.input.GetMouseState().LeftButton == ButtonState.Pressed) return;
        if (!CursorAt(icon)) tm.snapCursorToCurrentSnappedComponent();
    }

    /// <summary>Moves the top cursor to the next icon that way (0 up, 1 right, 2 down, 3 left), or leaves it where it is.
    /// False when this isn't the Start Screen, so the game moves it as usual.</summary>
    public static bool MoveTopCursor(IClickableMenu menu, int direction)
    {
        if (!OwnsTopCursor || activeInstance == null || menu is not TitleMenu tm || tm != Title || TitleMenu.subMenu != null) return false;
        if (activeInstance.TopIcon(tm) is not { } from) return true;

        ClickableComponent best = null;
        float bestCost = float.MaxValue;
        foreach (var c in TopIcons(tm))
        {
            float x = c.bounds.Center.X - from.bounds.Center.X, y = c.bounds.Center.Y - from.bounds.Center.Y;
            float ahead = direction switch { 0 => -y, 1 => x, 2 => y, _ => -x };
            float aside = Math.Abs(direction is 0 or 2 ? x : y);
            // The icons sit in the corners, far apart, so "that way" is generous; an icon nearly straight ahead still wins.
            if (c == from || ahead <= 0f || ahead < aside * 0.35f) continue;
            float cost = ahead + aside * 2f;
            if (cost < bestCost) { best = c; bestCost = cost; }
        }

        var to = best ?? from;
        activeInstance.topIconId = to.myID;
        tm.currentlySnappedComponent = to;
        tm.snapCursorToCurrentSnappedComponent();
        if (best != null) Game1.playSound("shiny4");
        return true;
    }

    static bool IsOppositeDir(int a, int b)
        => (a == 1 && b == 2) || (a == 2 && b == 1) || (a == 3 && b == 4) || (a == 4 && b == 3);

    static void ActivateButton(TitleMenu tm, ClickableTextureComponent c)
    {
        if (Title != tm || TitleMenu.subMenu != null) return;
        // Its copy on top is hidden, and hidden buttons ignore clicks: show it just for this one.
        c.visible = true;
        try { tm.receiveLeftClick(c.bounds.Center.X, c.bounds.Center.Y); }
        finally { c.visible = false; }
    }

    /// <summary>Gives the top screen its buttons back, for when this screen goes away.</summary>
    public void ShowTopButtons()
    {
        foreach (var c in hidden) c.visible = true;
        hidden.Clear();
        ClearPadOwnership();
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
        Rectangle? selectedRect = null;

        for (int i = 0; i < Math.Min(shown, buttons.Count); i++)
        {
            // Pops in: a quarter bigger, settling over a fifth of a second.
            float t = Math.Clamp((Game1.ticks - shownAt[i]) / 12f, 0f, 1f), pop = 1f + 0.25f * (1f - t) * (1f - t);
            var c = buttons[i];
            var at = new Rectangle(x0 + i % 2 * (w + gap), y0 + i / 2 * (h + gap), w, h);

            bool isSelected = bottomFocused && i == selectedIndex;
            float focusScale = isSelected ? 1.06f : 1f;

            // Use Stardew's native hovered/golden button art (58px below the normal sprite) when selected with joystick!
            var src = isSelected && c.sourceRect.Y + c.sourceRect.Height * 2 <= tm.titleButtonsTexture.Height
                ? new Rectangle(c.sourceRect.X, c.sourceRect.Y + c.sourceRect.Height, c.sourceRect.Width, c.sourceRect.Height)
                : c.sourceRect;

            b.Draw(
                tm.titleButtonsTexture,
                at.Center.ToVector2(),
                src,
                Color.White,
                0f,
                new Vector2(src.Width / 2f, src.Height / 2f),
                k * pop * focusScale,
                SpriteEffects.None,
                0f);

            if (isSelected)
                selectedRect = at;

            int idx = i;
            S.Hot(at, () =>
            {
                selectedIndex = idx;
                bottomFocused = true;
                ActivateButton(tm, c);
            }, glow: false);
        }

        // Draw Stardew's crisp native pointer hand at the corner of the joystick-selected button
        if (selectedRect is Rectangle sel)
        {
            float bob = MathF.Sin(Game1.ticks / 9f) * 4f;
            float cursorScale = Math.Max(3f, k * 0.9f);
            b.Draw(
                Game1.mouseCursors,
                new Vector2(sel.Right - (int)(12 * k) + bob, sel.Bottom - (int)(12 * k) + bob),
                new Rectangle(0, 0, 16, 16),
                Color.White,
                0f,
                Vector2.Zero,
                cursorScale,
                SpriteEffects.None,
                0f);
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
        // A tap anywhere will do; the button says so without covering the view.
        Big.Skip(b, r);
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
