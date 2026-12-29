using System;
using System.IO;
using System.Reflection;
using Cinderbox.Game.Mobile;
using Cinderbox.Game.Mobile.Hooks;
using HarmonyLib;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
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
    private static FieldInfo? _game1Field;
    private static PropertyInfo? _isMainInstanceProp;
    private static FieldInfo? _optionsField;
    private static PropertyInfo? _zoomProp;
    private static Action? _pushUiMode;
    private static Action? _popUiMode;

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

            // 4b. Play back top-screen touches right before the game reads the mouse. InputState.UpdateStates runs at the
            // start of every tick, on the title screen and in menus too, unlike UpdateControlInput above.
            _game1Field = game1Type?.GetField("game1", BindingFlags.Public | BindingFlags.Static);
            _isMainInstanceProp = game1Type?.GetProperty("IsMainInstance", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            _pushUiMode = StaticAction(game1Type, "PushUIMode");
            _popUiMode = StaticAction(game1Type, "PopUIMode");
            TouchBridge.CanSplit = IsSplittableMenuActive;
            TouchBridge.GameSize = GetGameSize;
            TouchBridge.SetRealScrollWheel = SetRealScrollWheel;
            _optionsField = game1Type?.GetField("options", BindingFlags.Public | BindingFlags.Static);
            _zoomProp = _optionsField?.FieldType.GetProperty("desiredBaseZoomLevel", BindingFlags.Public | BindingFlags.Instance);
            TouchBridge.GetZoom = GetZoom;
            TouchBridge.SetZoom = zoom => _zoomProp?.SetValue(_optionsField?.GetValue(null), zoom); // the game redoes its picture on the next tick
            var updateStates = sdvAsm.GetType("StardewValley.InputState")?.GetMethod("UpdateStates", BindingFlags.Public | BindingFlags.Instance);
            if (updateStates != null)
                _harmony.Patch(updateStates, prefix: new HarmonyMethod(typeof(HostPatches), nameof(Prefix_UpdateStates)));
            else
                Android.Util.Log.Error("ValleyDuo.HostPatches", "InputState.UpdateStates not found: the top screen won't respond to touch.");

            // 4c. Trigger presses MonoGame would lose. Apart from the rest, so a problem here can't stop the patches below.
            try
            {
                if (updateStates != null)
                    _harmony.Patch(updateStates, postfix: new HarmonyMethod(typeof(HostPatches), nameof(Postfix_UpdateStates)));
            }
            catch (Exception ex) { HostLog.Once("TriggerBridge", ex); }

            // 5. Patch Game1.drawHUD for PostScreenMenusHook & VirtualJoypad.DrawControls (SoManyButtons HD skins)
            var drawMethod = game1Type?.GetMethod("drawHUD", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            if (drawMethod != null)
            {
                _harmony.Patch(
                    drawMethod,
                    postfix: new HarmonyMethod(typeof(HostPatches), nameof(Postfix_DrawHud)));
            }

            // 5b. The picture belongs to the game's thread
            try
            {
                var createSurface = AccessTools.Method(typeof(MonoGameAndroidGameView), "CreateGLSurface")
                    ?? throw new MissingMethodException("MonoGameAndroidGameView.CreateGLSurface");
                _harmony.Patch(createSurface, prefix: new HarmonyMethod(typeof(HostPatches), nameof(Prefix_CreateGLSurface)));
            }
            catch (Exception ex) { HostLog.Once("CreateGLSurface", ex); }

            // 6. Vibration that follows the game
            Haptics.Install(_harmony, sdvAsm);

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
                    // Android reports this on its main thread. The game has its own, so it picks this up on its next tick.
                    var onResize = game1Type.GetMethod("OnClientSizeChanged", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                    AndroidGameWindow.WindowSizeChangedCallback = (w, h) =>
                        _pendingResize = () => onResize?.Invoke(game, new object?[] { androidWindow, EventArgs.Empty });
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

    /// <summary>
    /// While starting, SMAPI looks from Android's main thread whether the game has something to draw on, and makes it if
    /// not. The game's own thread may be remaking it at that very moment, and then the two would take it from each other.
    /// </summary>
    private static bool Prefix_CreateGLSurface() => Android.OS.Looper.MyLooper() != Android.OS.Looper.MainLooper;

    private static bool Prefix_GetSavesFolder(ref string __result)
    {
        AppPaths.EnsureDirectories();
        __result = AppPaths.Saves;
        return false;
    }

    /// <summary>True only while a menu with item stacks is open, where holding splits a stack. The pause menu counts on
    /// its inventory and crafting tabs alone: on the others a slow press would turn into a right click, which lets go
    /// of sliders and scroll bars.</summary>
    private static bool IsSplittableMenuActive()
    {
        if (!ConfigManager.Current.EnableHoldToSplit) return false;
        var menu = _activeMenuProp?.GetValue(null);
        if (menu == null) return false;
        var type = menu.GetType();
        if (type.Name == "GameMenu")
        {
            var page = type.GetMethod("GetCurrentPage", Type.EmptyTypes)?.Invoke(menu, null);
            return page?.GetType().Name is "InventoryPage" or "CraftingPage";
        }
        return type.Name is "ItemGrabMenu" or "ShopMenu" or "InventoryPage" or "MenuWithInventory";
    }

    private static float? GetZoom()
    {
        var menu = _activeMenuProp?.GetValue(null);
        // Placing a building or an animal shows the farm, though a menu is open.
        if (menu != null && !(menu.GetType().Name is "CarpenterMenu" or "PurchaseAnimalsMenu"
            && AccessTools.Field(menu.GetType(), "onFarm")?.GetValue(menu) is true))
            return null;
        return _optionsField?.GetValue(null) is { } options ? _zoomProp?.GetValue(options) as float? : null;
    }

    private static Action? StaticAction(Type? type, string name)
        => type?.GetMethod(name, BindingFlags.Public | BindingFlags.Static, null, Type.EmptyTypes, null) is MethodInfo m
            ? (Action)Delegate.CreateDelegate(typeof(Action), m)
            : null;

    private static readonly FieldInfo? PrimaryWindowField = typeof(Mouse).GetField("PrimaryWindow", BindingFlags.NonPublic | BindingFlags.Static);
    private static readonly FieldInfo? WindowMouseStateField = typeof(GameWindow).GetField("MouseState", BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance);
    private static readonly MethodInfo? SetScrollWheelMethod = typeof(MouseState).GetProperty("ScrollWheelValue")?.GetSetMethod(nonPublic: true);

    private static (int Width, int Height) GetGameSize()
    {
        if (PrimaryWindowField?.GetValue(null) is not GameWindow window) return (0, 0);
        var bounds = window.ClientBounds;
        return (bounds.Width, bounds.Height);
    }

    private static void SetRealScrollWheel(int value)
    {
        if (PrimaryWindowField?.GetValue(null) is not GameWindow window || WindowMouseStateField == null || SetScrollWheelMethod == null) return;
        object state = WindowMouseStateField.GetValue(window)!;
        SetScrollWheelMethod.Invoke(state, new object[] { value });
        WindowMouseStateField.SetValue(window, state);
    }

    private static void Prefix_UpdateStates()
    {
        if (!TouchBridge.HasWork) return;
        bool inMenu = false;
        try
        {
            // In split-screen co-op every player's game calls this; the touch screen belongs to the first.
            var game = _game1Field?.GetValue(null);
            if (game != null && _isMainInstanceProp?.GetValue(game) is false) return;

            // Mods answer a touch straight away, and their menu controls ask the game where the mouse is. Inside a menu
            // that has to be in menu coordinates, as it is when the game itself passes on a click.
            inMenu = _activeMenuProp?.GetValue(null) != null && _pushUiMode != null && _popUiMode != null;
            if (inMenu) _pushUiMode!();
            TouchBridge.Pump();
        }
        catch (Exception ex) { HostLog.Once("TouchBridge", ex); }
        finally { if (inMenu) _popUiMode!(); }
    }

    private static Action? _pendingResize;

    /// <param name="____currentGamepadState">InputState's own field, by Harmony's naming: three underscores and its name.</param>
    private static void Postfix_UpdateStates(ref GamePadState ____currentGamepadState)
    {
        try { System.Threading.Interlocked.Exchange(ref _pendingResize, null)?.Invoke(); }
        catch (Exception ex) { HostLog.Once("Resize", ex); }

        try
        {
            if (_game1Field?.GetValue(null) is { } game && _isMainInstanceProp?.GetValue(game) is false) return;
            TriggerBridge.Apply(ref ____currentGamepadState);
        }
        catch (Exception ex) { HostLog.Once("TriggerBridge", ex); }
    }

    private static bool Prefix_UpdateControlInput()
    {
        try
        {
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

            // The other hook, InvokePostScreenMenusInput, is TouchBridge's business. It must not skip this method: while a
            // finger holds one of SoManyToolbars' key buttons, this is what acts on that key.
            if (MobileInputHook.InvokePreInput())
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

/// <summary>Writes each different problem to logcat once, so a bug that repeats every tick can't flood it.</summary>
internal static class HostLog
{
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, bool> Seen = new();

    internal static void Once(string where, Exception ex)
    {
        var root = ex is TargetInvocationException { InnerException: not null } ? ex.InnerException! : ex;
        if (Seen.TryAdd($"{where}|{root.GetType().Name}|{root.Message}", true))
            Android.Util.Log.Warn("ValleyDuo.Host", $"{where}: {ex}");
    }
}
