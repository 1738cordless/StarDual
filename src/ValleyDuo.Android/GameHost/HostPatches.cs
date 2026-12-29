using System;
using System.IO;
using System.Reflection;
using Cinderbox.Game.Mobile;
using Cinderbox.Game.Mobile.Hooks;
using HarmonyLib;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ValleyDuo.Services;

namespace ValleyDuo.GameHost;

/// <summary>
/// Host-level Harmony patches applied inside the :game process before SMAPI starts and after mods load.
/// Redirects Desktop Stardew Valley saves, startup preferences, and content paths to /storage/emulated/0/ValleyDuo/desktop/,
/// wires MonoGame's TitleContainer.ExternalContentRoot, and integrates the Cinderbox compatibility bridge.
/// </summary>
public static class HostPatches
{
    private static Harmony? _harmony;
    private static bool _appliedBeforeSmapi;
    private static bool _appliedAfterMods;
    private static bool _centeredStartupCursor;
    private static Type? _game1Type;
    private static PropertyInfo? _activeMenuProp;
    private static PropertyInfo? _uiViewportProp;
    private static MethodInfo? _getMouseXMethod;
    private static MethodInfo? _getMouseYMethod;
    private static MethodInfo? _setMousePosMethod;

    public static void ApplyBeforeSmapiStart()
    {
        if (_appliedBeforeSmapi) return;
        _appliedBeforeSmapi = true;

        try
        {
            AppPaths.EnsureDirectories();
            Game1Compat.InitializeFromConfig();

            // CRITICAL for MonoGame Android: tell TitleContainer to read XNB/PNG/JSON from external GameFiles/Content
            TitleContainer.ExternalContentRoot = AppPaths.GameContent;
            Directory.SetCurrentDirectory(AppPaths.GameFiles);
            Environment.SetEnvironmentVariable("XDG_CONFIG_HOME", AppPaths.DesktopRoot);

            _harmony = new Harmony("com.cordless.valleyduo.host");

            var sdvAsm = AssemblyResolverHost.Resolve(new AssemblyName("Stardew Valley"));
            if (sdvAsm == null)
            {
                Android.Util.Log.Error("ValleyDuo.HostPatches", "Could not resolve 'Stardew Valley' assembly.");
                return;
            }

            var programType = sdvAsm.GetType("StardewValley.Program");
            if (programType != null)
            {
                // 1. Redirect Program.GetAppDataFolder(string subfolder, bool createIfMissing)
                var getAppData = programType.GetMethod(
                    "GetAppDataFolder",
                    BindingFlags.Public | BindingFlags.Static,
                    null,
                    new[] { typeof(string), typeof(bool) },
                    null);
                if (getAppData != null)
                {
                    _harmony.Patch(
                        getAppData,
                        prefix: new HarmonyMethod(typeof(HostPatches), nameof(Prefix_GetAppDataFolder)));
                    Android.Util.Log.Info("ValleyDuo.HostPatches", "Patched Program.GetAppDataFolder(string, bool) -> ValleyDuo/desktop");
                }

                // 2. Redirect Program.GetLocalAppDataFolder(string subfolder, bool createIfMissing)
                var getLocalAppData = programType.GetMethod(
                    "GetLocalAppDataFolder",
                    BindingFlags.Public | BindingFlags.Static,
                    null,
                    new[] { typeof(string), typeof(bool) },
                    null);
                if (getLocalAppData != null)
                {
                    _harmony.Patch(
                        getLocalAppData,
                        prefix: new HarmonyMethod(typeof(HostPatches), nameof(Prefix_GetAppDataFolder)));
                }

                // 3. Redirect Program.GetSavesFolder() directly -> /storage/emulated/0/ValleyDuo/desktop/Saves
                var getSaves = programType.GetMethod("GetSavesFolder", BindingFlags.Public | BindingFlags.Static);
                if (getSaves != null)
                {
                    _harmony.Patch(
                        getSaves,
                        prefix: new HarmonyMethod(typeof(HostPatches), nameof(Prefix_GetSavesFolder)));
                    Android.Util.Log.Info("ValleyDuo.HostPatches", "Patched Program.GetSavesFolder() -> ValleyDuo/desktop/Saves");
                }
            }

            // 4. Patch Game1.UpdateControlInput for MobileInputHook (SoManyElements / SoManyToolbars)
            var game1Type = sdvAsm.GetType("StardewValley.Game1");
            _game1Type = game1Type;
            _activeMenuProp = game1Type?.GetProperty("activeClickableMenu", BindingFlags.Public | BindingFlags.Static);
            _uiViewportProp = game1Type?.GetProperty("uiViewport", BindingFlags.Public | BindingFlags.Static);
            _getMouseXMethod = game1Type?.GetMethod("getMouseX", BindingFlags.Public | BindingFlags.Static, null, Type.EmptyTypes, null);
            _getMouseYMethod = game1Type?.GetMethod("getMouseY", BindingFlags.Public | BindingFlags.Static, null, Type.EmptyTypes, null);
            _setMousePosMethod = game1Type?.GetMethod("setMousePosition", BindingFlags.Public | BindingFlags.Static, null, new[] { typeof(int), typeof(int), typeof(bool) }, null);
            var updateControlInput = game1Type?.GetMethod("UpdateControlInput", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            if (updateControlInput != null)
            {
                _harmony.Patch(
                    updateControlInput,
                    prefix: new HarmonyMethod(typeof(HostPatches), nameof(Prefix_UpdateControlInput)));
            }

            // 5. Patch Game1.drawHUD for PostScreenMenusHook & VirtualJoypad.DrawControls (SoManyButtons HD skins)
            var drawMethod = game1Type?.GetMethod("drawHUD", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            if (drawMethod != null)
            {
                _harmony.Patch(
                    drawMethod,
                    postfix: new HarmonyMethod(typeof(HostPatches), nameof(Postfix_DrawHud)));
            }

            Android.Util.Log.Info("ValleyDuo.HostPatches", "Pre-SMAPI host patches applied successfully.");
        }
        catch (Exception ex)
        {
            Android.Util.Log.Error("ValleyDuo.HostPatches", $"ApplyBeforeSmapiStart failed: {ex}");
        }
    }

    public static void ApplyAfterModsInitialized()
    {
        if (_appliedAfterMods) return;
        _appliedAfterMods = true;

        try
        {
            var sdvAsm = AssemblyResolverHost.Resolve(new AssemblyName("Stardew Valley"));
            var game1Type = sdvAsm?.GetType("StardewValley.Game1");
            if (game1Type == null) return;

            var runnerProp = game1Type.GetProperty("game1", BindingFlags.Public | BindingFlags.Static);
            if (runnerProp?.GetValue(null) is Game game)
            {
                // Bind internal AndroidGameActivity.Game so OnResume automatically restores fullscreen & focuses GameView
                if (Game.Activity is AndroidGameActivity aga)
                {
                    var gameProp = typeof(AndroidGameActivity).GetProperty("Game", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                    var getter = gameProp?.GetGetMethod(nonPublic: true);
                    var setter = gameProp?.GetSetMethod(nonPublic: true);
                    if (getter?.Invoke(aga, null) == null)
                        setter?.Invoke(aga, new object[] { game });
                }

                if (game.Window is AndroidGameWindow androidWindow)
                {
                    AndroidGameWindow.WindowSizeChangedCallback = (w, h) =>
                    {
                        try
                        {
                            var onResize = game1Type.GetMethod("OnClientSizeChanged", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                            onResize?.Invoke(game, new object?[] { androidWindow, EventArgs.Empty });
                        }
                        catch { }
                    };
                }
            }

            Android.Util.Log.Info("ValleyDuo.HostPatches", "Post-mods host patches applied.");
        }
        catch (Exception ex)
        {
            Android.Util.Log.Warn("ValleyDuo.HostPatches", $"ApplyAfterModsInitialized warning: {ex.Message}");
        }
    }

    private static bool Prefix_GetAppDataFolder(string subfolder, bool createIfMissing, ref string __result)
    {
        AppPaths.EnsureDirectories();
        string path = string.IsNullOrWhiteSpace(subfolder)
            ? AppPaths.DesktopRoot
            : Path.Combine(AppPaths.DesktopRoot, subfolder);
        if (createIfMissing)
        {
            try { Directory.CreateDirectory(path); } catch { }
        }
        __result = path;
        return false;
    }

    private static bool Prefix_GetSavesFolder(ref string __result)
    {
        AppPaths.EnsureDirectories();
        __result = AppPaths.Saves;
        return false;
    }

    /// <summary>True ONLY when Stardew is showing an inventory/chest/shop menu where Hold-to-Split makes sense.</summary>
    public static bool IsInventoryMenuActive()
    {
        try
        {
            var menu = _activeMenuProp?.GetValue(null);
            if (menu == null) return false;
            var name = menu.GetType().Name;
            return name is "GameMenu" or "ItemGrabMenu" or "ShopMenu" or "InventoryPage" or "MenuWithInventory";
        }
        catch { return false; }
    }

    private static bool Prefix_UpdateControlInput()
    {
        try
        {
            // Drain queued DirectTouchEvents cleanly on the MonoGame Game Thread before PreInput hooks run!
            Cinderbox.Game.Input.DirectTouchEvents.DrainOnGameThread();

            // Move Android MonoGame's initial (0, 0) top-left cursor to screen center once on TitleMenu startup
            if (!_centeredStartupCursor && _activeMenuProp != null && _getMouseXMethod != null && _getMouseYMethod != null && _setMousePosMethod != null)
            {
                var menu = _activeMenuProp.GetValue(null);
                if (menu != null && menu.GetType().Name == "TitleMenu")
                {
                    int mx = (int)(_getMouseXMethod.Invoke(null, null) ?? 0);
                    int my = (int)(_getMouseYMethod.Invoke(null, null) ?? 0);
                    if (mx <= 2 && my <= 2)
                    {
                        var vpObj = _uiViewportProp?.GetValue(null);
                        if (vpObj != null)
                        {
                            var vpType = vpObj.GetType();
                            int w = (int)(vpType.GetField("Width")?.GetValue(vpObj) ?? vpType.GetProperty("Width")?.GetValue(vpObj) ?? 0);
                            int h = (int)(vpType.GetField("Height")?.GetValue(vpObj) ?? vpType.GetProperty("Height")?.GetValue(vpObj) ?? 0);
                            if (w > 100 && h > 100)
                            {
                                _setMousePosMethod.Invoke(null, new object[] { w / 2, h / 2, true });
                                _centeredStartupCursor = true;
                            }
                        }
                    }
                    else
                    {
                        _centeredStartupCursor = true;
                    }
                }
            }

            if (MobileInputHook.InvokePreInput())
                return false;
            if (MobileInputHook.InvokePostScreenMenusInput())
                return false;
        }
        catch { }
        return true;
    }

    private static void Postfix_DrawHud(object __instance)
    {
        try
        {
            var sbField = __instance.GetType().GetField("spriteBatch", BindingFlags.Public | BindingFlags.Static);
            if (sbField?.GetValue(null) is SpriteBatch sb)
            {
                MobileInputHook.InvokePostScreenMenus(sb);

                // NEVER invoke VirtualJoypad.DrawControls (which SoManyButtons patches to draw on-screen A/B buttons!)
                // when in ControllerOnly/TapToMove mode or when a physical handheld/gamepad is attached!
                if (VirtualJoypadOverlayView.ShouldShowVirtualButtonsNow())
                    VirtualJoypad.Instance.DrawControls(sb);
            }
        }
        catch { }
    }
}
