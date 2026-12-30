using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Extensions;
using StardewValley.Menus;

namespace ValleyDuo;

/// <summary>Leaves out the pieces of the top HUD that moved to the second screen, one by one. The game's HUD as a whole
/// stays on, so icons and bars other mods add to it keep working. Each patch stands alone: if one can't be made,
/// that piece simply stays on the top screen.</summary>
public static class HudPatches
{
    static ModConfig config;
    static Bumpers bumpers;
    static Func<bool> showing = () => false;
    static IMonitor monitor;
    static bool vitalsFromOtherMod;

    static bool On => Context.ScreenId == 0 && showing();
    public static bool HidesClock => On && config.MoveClock;
    static bool HidesToolbar => On && config.MoveToolbar;
    static bool HidesBars => On && config.MoveBars;
    static bool HidesBuffs => On && config.MoveBuffs;

    /// <param name="secondScreenUp">Whether the second screen is showing right now; if not, nothing is hidden.</param>
    public static void Apply(Harmony harmony, IMonitor log, IModHelper helper, ModConfig cfg, Bumpers pads, Func<bool> secondScreenUp)
    {
        monitor = log; config = cfg; bumpers = pads; showing = secondScreenUp;
        var first = Priority.First;
        var last = Priority.Last;

        Try("the toolbar", () =>
        {
            harmony.Patch(Need(typeof(Toolbar), "draw", typeof(SpriteBatch)), prefix: Mine(nameof(SkipToolbar), first));
            harmony.Patch(Need(typeof(Toolbar), "isWithinBounds", typeof(int), typeof(int)), postfix: Mine(nameof(NoToolbarTouch), last));
        });
        Try("the clock", () =>
        {
            harmony.Patch(Need(typeof(DayTimeMoneyBox), "draw", typeof(SpriteBatch)), prefix: Mine(nameof(SkipClock), first));
            harmony.Patch(Need(typeof(DayTimeMoneyBox), "isWithinBounds", typeof(int), typeof(int)), postfix: Mine(nameof(NoClockTouch), last));
        });
        Try("the buff icons", () =>
        {
            harmony.Patch(Need(typeof(BuffsDisplay), "draw", typeof(SpriteBatch)), prefix: Mine(nameof(SkipBuffs), first));
            harmony.Patch(Need(typeof(BuffsDisplay), "isWithinBounds", typeof(int), typeof(int)), postfix: Mine(nameof(NoBuffsTouch), last));
        });
        Try("the energy and health bars", () => harmony.Patch(Need(typeof(Game1), "drawHUD"), transpiler: Mine(nameof(MoveBars), last)));
        Try("the bumpers", () => harmony.Patch(Need(typeof(Farmer), "shiftToolbar", typeof(bool)), prefix: Mine(nameof(SkipRowSwap), first)));
        Try("the title screen joystick", () =>
        {
            var basePad = Need(typeof(InputState), "GetGamePadState");
            harmony.Patch(basePad, postfix: Mine(nameof(FilterTitlePad), last));
            // SMAPI's SInputState subclasses InputState; patch its override too if declared!
            var runtimeInputType = Game1.input?.GetType();
            if (runtimeInputType != null && runtimeInputType != typeof(InputState))
            {
                var subPad = AccessTools.DeclaredMethod(runtimeInputType, "GetGamePadState");
                if (subPad != null)
                    harmony.Patch(subPad, postfix: Mine(nameof(FilterTitlePad), last));
            }
            harmony.Patch(Need(typeof(TitleMenu), "receiveGamePadButton", typeof(Buttons)), prefix: Mine(nameof(Prefix_TitleGamePadButton), first));
            harmony.Patch(Need(typeof(IClickableMenu), "drawMouse", typeof(SpriteBatch), typeof(bool), typeof(int)), prefix: Mine(nameof(SkipTopTitleMouse), first));
            harmony.Patch(Need(typeof(IClickableMenu), "applyMovementKey", typeof(int)), prefix: Mine(nameof(KeepTitleCursorOnIcons), first));
        });

        // Cinderbox's clock box add-on draws its touch buttons after the clock, even when the clock is skipped.
        if (helper.ModRegistry.IsLoaded("Cinderbox.DayTimeMoneyBox"))
            Optional("Cinderbox DayTimeMoneyBox", () =>
            {
                var type = AccessTools.TypeByName("Cinderbox.DayTimeMoneyBox.DayTimeMoneyBoxPatches");
                harmony.Patch(Need(type, "Draw_Postfix"), prefix: Mine(nameof(SkipClockExtras), first));
            });

        // SoManyToolbars replaces the game's toolbar with its own. The ones that only show the bag moved down here; its
        // action and key buttons stay on top. While its editor is open everything is visible, so they can be set up.
        if (helper.ModRegistry.IsLoaded("ekyso.SoManyToolbars"))
            Optional("SoManyToolbars", () =>
            {
                var type = AccessTools.TypeByName("SoManyToolbars.Framework.Runtime.Toolbar");
                harmony.Patch(Need(type, "ShouldDraw"), postfix: Mine(nameof(NoModToolbar), last));
                harmony.Patch(Need(type, "ShouldReceiveInput"), postfix: Mine(nameof(NoModToolbar), last));
            });

        // UI Info Suite 2 Redux draws its own energy and health bars in place of the game's.
        if (helper.ModRegistry.IsLoaded("Ekyso.UiInfoSuite2Redux"))
            Optional("UI Info Suite 2 Redux", () =>
            {
                var type = AccessTools.TypeByName("UIInfoSuite2Redux.UIElements.ShowVitalsPosition");
                harmony.Patch(Need(type, "OnRenderingHud"), prefix: Mine(nameof(SkipModBars), first));
                vitalsFromOtherMod = true;
            });
    }

    static HarmonyMethod Mine(string name, int priority) => new(typeof(HudPatches), name) { priority = priority };

    static MethodInfo Need(Type type, string name, params Type[] args)
    {
        if (type == null) throw new MissingMemberException("type for " + name);
        return (args.Length > 0 ? AccessTools.Method(type, name, args) : AccessTools.Method(type, name)) ?? throw new MissingMethodException(type.FullName, name);
    }

    static void Try(string what, Action patch)
    {
        try { patch(); }
        catch (Exception ex) { monitor.Log($"Couldn't move {what}, so that stays on the top screen too: {ex.Message}", LogLevel.Warn); }
    }

    static void Optional(string mod, Action patch)
    {
        try { patch(); }
        catch (Exception ex) { monitor.Log($"{mod} looks different from the version this was made for; its HUD pieces stay on the top screen. ({ex.Message})", LogLevel.Debug); }
    }

    // ---------- patches ----------

    static bool SkipToolbar() => !HidesToolbar;
    static bool SkipClock() => !HidesClock;
    static bool SkipClockExtras() => !HidesClock;
    static bool SkipBuffs() => !HidesBuffs;
    static bool SkipModBars() => !HidesBars;
    static void NoToolbarTouch(ref bool __result) => __result &= !HidesToolbar;
    static void NoClockTouch(ref bool __result) => __result &= !HidesClock;
    static void NoBuffsTouch(ref bool __result) => __result &= !HidesBuffs;
    static bool SkipRowSwap(bool right) => !(On && bumpers.Blocks(right));

    /// <summary>On the main Start Screen only: the D-pad goes from icon to icon on the top screen, never to New, Load,
    /// Co-op and Exit, which are on the second screen.</summary>
    static bool KeepTitleCursorOnIcons(IClickableMenu __instance, int direction)
        => !(On && config.TitleOnSecondScreen && TitleView.MoveTopCursor(__instance, direction));

    /// <summary>Hides the top-screen cursor on the Start Screen during the intro and whenever it isn't on an icon.
    /// Back to normal as soon as the user picks a menu option (TitleMenu.subMenu != null).</summary>
    static bool SkipTopTitleMouse(IClickableMenu __instance)
    {
        if (On && config.TitleOnSecondScreen && __instance is TitleMenu && TitleMenu.subMenu == null
            && TitleView.HideTopCursor)
            return false;
        return true;
    }

    /// <summary>On the main Start Screen only: keeps Left Stick & bottom-focused A off the top screen's
    /// TitleMenu while letting D-Pad (and top-focused A) pass straight through untouched.</summary>
    static bool Prefix_TitleGamePadButton(TitleMenu __instance, Buttons button)
    {
        if (!On || !TitleView.OwnsLeftStick || TitleMenu.subMenu != null)
            return true;

        if (button is Buttons.DPadUp or Buttons.DPadDown or Buttons.DPadLeft or Buttons.DPadRight)
        {
            TitleView.NotifyDpadPressed();
            return true;
        }

        if (button is Buttons.LeftThumbstickLeft or Buttons.LeftThumbstickRight or Buttons.LeftThumbstickUp or Buttons.LeftThumbstickDown)
        {
            return false;
        }

        if (button == Buttons.A && TitleView.OwnsConfirmA)
        {
            return false;
        }

        return true;
    }

    /// <summary>ONLY on the main Title start screen when Valley Duo shows New/Load/Co-op/Exit on Display 2:
    /// isolates the Left Joystick (and A while bottom screen is focused) so the Left Joystick cleanly drives
    /// the bottom screen while the D-pad stays 100% native on the top screen. Zero effect anywhere else!</summary>
    static void FilterTitlePad(ref GamePadState __result)
    {
        if (!On || TitleView.ReadingRawPad) return;
        bool stripStick = TitleView.OwnsLeftStick;
        bool stripA = TitleView.OwnsConfirmA;
        if (!stripStick && !stripA) return;

        var sticks = stripStick
            ? new GamePadThumbSticks(Vector2.Zero, __result.ThumbSticks.Right)
            : __result.ThumbSticks;

        Buttons kept = 0;
        if (!stripA && __result.IsButtonDown(Buttons.A)) kept |= Buttons.A;
        if (__result.IsButtonDown(Buttons.B)) kept |= Buttons.B;
        if (__result.IsButtonDown(Buttons.X)) kept |= Buttons.X;
        if (__result.IsButtonDown(Buttons.Y)) kept |= Buttons.Y;
        if (__result.IsButtonDown(Buttons.Start)) kept |= Buttons.Start;
        if (__result.IsButtonDown(Buttons.Back)) kept |= Buttons.Back;
        if (__result.IsButtonDown(Buttons.LeftShoulder)) kept |= Buttons.LeftShoulder;
        if (__result.IsButtonDown(Buttons.RightShoulder)) kept |= Buttons.RightShoulder;
        if (__result.IsButtonDown(Buttons.LeftStick)) kept |= Buttons.LeftStick;
        if (__result.IsButtonDown(Buttons.RightStick)) kept |= Buttons.RightStick;
        if (__result.IsButtonDown(Buttons.BigButton)) kept |= Buttons.BigButton;
        if (__result.IsButtonDown(Buttons.LeftTrigger)) kept |= Buttons.LeftTrigger;
        if (__result.IsButtonDown(Buttons.RightTrigger)) kept |= Buttons.RightTrigger;
        if (__result.IsButtonDown(Buttons.RightThumbstickUp)) kept |= Buttons.RightThumbstickUp;
        if (__result.IsButtonDown(Buttons.RightThumbstickDown)) kept |= Buttons.RightThumbstickDown;
        if (__result.IsButtonDown(Buttons.RightThumbstickLeft)) kept |= Buttons.RightThumbstickLeft;
        if (__result.IsButtonDown(Buttons.RightThumbstickRight)) kept |= Buttons.RightThumbstickRight;
        if (!stripStick)
        {
            if (__result.IsButtonDown(Buttons.LeftThumbstickUp)) kept |= Buttons.LeftThumbstickUp;
            if (__result.IsButtonDown(Buttons.LeftThumbstickDown)) kept |= Buttons.LeftThumbstickDown;
            if (__result.IsButtonDown(Buttons.LeftThumbstickLeft)) kept |= Buttons.LeftThumbstickLeft;
            if (__result.IsButtonDown(Buttons.LeftThumbstickRight)) kept |= Buttons.LeftThumbstickRight;
        }

        __result = new GamePadState(sticks, __result.Triggers, new GamePadButtons(kept), __result.DPad);
    }

    /// <summary>drawHUD places the bars by the screen's safe area and does more besides, so only that area is changed:
    /// while the bars live on the second screen they are placed far outside the picture. Runs after other mods' changes;
    /// if one of them already moved the bars there is nothing left to do here.</summary>
    static IEnumerable<CodeInstruction> MoveBars(IEnumerable<CodeInstruction> code)
    {
        var to = AccessTools.Method(typeof(HudPatches), nameof(BarsArea));
        int changed = 0;
        foreach (var line in code)
        {
            if (line.operand is MethodInfo m && m.Name == "GetTitleSafeArea" && m.IsStatic && m.ReturnType == typeof(Rectangle)
                && m.GetParameters() is { Length: 1 } args && args[0].ParameterType == typeof(Viewport))
            {
                changed++;
                yield return new CodeInstruction(OpCodes.Call, to) { labels = line.labels, blocks = line.blocks };
            }
            else yield return line;
        }
        if (changed == 0 && !vitalsFromOtherMod) monitor.Log("The energy and health bars are drawn in a way this mod doesn't know, so they stay on the top screen too.", LogLevel.Debug);
    }

    static Rectangle BarsArea(Viewport viewport) => HidesBars ? new Rectangle(100000, 100000, viewport.Width, viewport.Height) : viewport.GetTitleSafeArea();

    // ---------- SoManyToolbars ----------

    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<object, object> bagOnly = new();
    static int bagOnlyTick;

    static void NoModToolbar(object __instance, ref bool __result)
    {
        if (!__result || !config.MoveModToolbars || !HidesToolbar || Game1.activeClickableMenu != null) return;
        try { if (OnlyShowsBag(__instance)) __result = false; }
        catch (Exception ex) { monitor.LogOnce($"SoManyToolbars' toolbars stay on the top screen: {ex.Message}", LogLevel.Debug); }
    }

    /// <summary>All its filled slots are bag slots. Looked up again now and then, as it can be edited.</summary>
    static bool OnlyShowsBag(object toolbar)
    {
        if (Game1.ticks - bagOnlyTick > 60) { bagOnly.Clear(); bagOnlyTick = Game1.ticks; }
        if (bagOnly.TryGetValue(toolbar, out var known)) return (bool)known;
        bool any = false, only = true;
        var sockets = (System.Collections.IEnumerable)(AccessTools.Field(toolbar.GetType(), "Sockets")?.GetValue(toolbar) ?? AccessTools.Property(toolbar.GetType(), "Sockets")?.GetValue(toolbar));
        foreach (var socket in sockets ?? Array.Empty<object>())
        {
            var binding = AccessTools.Field(socket.GetType(), "Binding")?.GetValue(socket) ?? AccessTools.Property(socket.GetType(), "Binding")?.GetValue(socket);
            switch (binding?.GetType().Name)
            {
                case null: case "EmptyBinding": break;
                case "InventoryBinding": any = true; break;
                default: only = false; break;
            }
        }
        bagOnly.Add(toolbar, any && only);
        return any && only;
    }
}
