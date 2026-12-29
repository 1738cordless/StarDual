using System;
using System.Reflection;
using HarmonyLib;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Menus;

namespace ValleyDuo;

/// <summary>Moves the shipping bin's controls off the top screen. Better Shipping Menu puts an amount box and a Ship
/// button under the bag there; while the second screen is up those are switched off for as long as the bin is open, and
/// pressing an item on top picks it for the buttons down here. Without a second screen everything stays as it was.</summary>
static class BinControls
{
    static Shell shell;
    static IMonitor monitor;
    static Func<bool> showing = () => false;

    // Better Shipping Menu's own switch. Only the value in memory changes: its setting is never saved from here.
    static FieldInfo topSwitch;
    static bool switchedOff;

    public static void Apply(Harmony harmony, IMonitor log, IModHelper helper, Shell s, Func<bool> secondScreenUp)
    {
        shell = s; monitor = log; showing = secondScreenUp;
        try
        {
            HarmonyMethod Mine(string name, int priority) => new(typeof(BinControls), name) { priority = priority };
            harmony.Patch(AccessTools.Method(typeof(ItemGrabMenu), nameof(ItemGrabMenu.receiveLeftClick), new[] { typeof(int), typeof(int), typeof(bool) }), prefix: Mine(nameof(PressOnTop), Priority.First));
            harmony.Patch(AccessTools.Method(typeof(InventoryMenu), nameof(InventoryMenu.draw), new[] { typeof(SpriteBatch), typeof(int), typeof(int), typeof(int) }), postfix: Mine(nameof(MarkPicked), Priority.Last));
            harmony.Patch(AccessTools.Method(typeof(ItemGrabMenu), nameof(ItemGrabMenu.initializeShippingBin)), prefix: Mine(nameof(BinOpening), Priority.First));
        }
        catch (Exception ex)
        {
            monitor.Log($"Couldn't move the shipping bin's buttons, so they stay on the top screen too: {ex.Message}", LogLevel.Warn);
            return;
        }
        if (!helper.ModRegistry.IsLoaded("Cinderbox.BetterShippingMenu")) return;
        var field = AccessTools.TypeByName("Cinderbox.BetterShippingMenu.ShippingMenuState")?.GetField("_shippingBinEnabled", BindingFlags.Static | BindingFlags.NonPublic);
        if (field?.FieldType == typeof(bool)) topSwitch = field;
        else monitor.Log("Better Shipping Menu looks different from the version this was made for; its buttons stay on the top screen.", LogLevel.Debug);
    }

    static bool Up => Context.ScreenId == 0 && showing();
    static bool Ours(IClickableMenu menu) => menu is ItemGrabMenu { shippingBin: true } && Up && !shell.GaveUpOn(menu);

    /// <summary>Every tick: gives the top screen its buttons back once the bin is closed or the second screen is gone.</summary>
    public static void Tick() => Switch(off: Ours(Game1.activeClickableMenu));

    static void Switch(bool off)
    {
        if (topSwitch == null || off == switchedOff) return;
        try
        {
            // Nothing to do, or to put back later, if the player turned it off.
            if (off && topSwitch.GetValue(null) is not true) return;
            topSwitch.SetValue(null, !off);
            switchedOff = off;
        }
        catch (Exception ex)
        {
            topSwitch = null;
            monitor.Log($"Couldn't switch Better Shipping Menu's buttons: {ex.Message}", LogLevel.Debug);
        }
    }

    // ---------- patches ----------

    /// <summary>Before the menu lists what a controller can reach, so the cursor can't land on a button that isn't there.</summary>
    static void BinOpening(ItemGrabMenu __instance)
    {
        if (Up && !shell.GaveUpOn(__instance)) Switch(off: true);
    }

    static bool PressOnTop(ItemGrabMenu __instance, int x, int y)
    {
        try
        {
            if (__instance != Game1.activeClickableMenu || __instance.heldItem != null || __instance.GetChildMenu() != null
                || !Ours(__instance) || shell.Current is not BinView bin) return true;
            return !(__instance.inventory?.getItemAt(x, y) is Item item && bin.PressOnTop(item));
        }
        catch (Exception ex)
        {
            monitor.LogOnce($"Picking something for the shipping bin on the top screen failed: {ex}", LogLevel.Error);
            return true;
        }
    }

    /// <summary>The red frame around the picked item, on the top screen as well.</summary>
    static void MarkPicked(InventoryMenu __instance, SpriteBatch b)
    {
        if (Game1.activeClickableMenu is not ItemGrabMenu { shippingBin: true } menu || menu.inventory != __instance
            || !Ours(menu) || shell.Current is not BinView { MarkedSlot: >= 0 and int i } || i >= __instance.inventory.Count) return;
        var slot = __instance.inventory[i];
        b.Draw(Game1.menuTexture, new Vector2(slot.bounds.X, slot.bounds.Y), Game1.getSourceRectForStandardTileSheet(Game1.menuTexture, 56), Color.White);
        if (shell.BagItem(i) is Item item) Shell.DrawStack(b, item, slot.bounds, slot.scale, 1f);
    }
}
