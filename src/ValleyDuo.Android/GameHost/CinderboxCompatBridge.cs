using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ValleyDuo.Services;

// Compatibility bridge namespace so every mod in the Essential Controls Pack
// (CinderTap, LetMeRemap, SoManyElements, SoManyToolbars, SoManyButtons, and all 11 Cinderbox Essentials)
// discovers Valley Duo's unified input, control style, pinch-zoom, hold-to-split, and virtual joypad hooks natively.

namespace Cinderbox.Game.Paths
{
    public static class AppPaths
    {
        public static string ActivePlatform => "Desktop";
        public static bool ActiveGameIsMobile => false;
    }
}

namespace Cinderbox.Game.Input
{
    public static class MenuHoldDriver
    {
        public static bool IsSplitActive { get; set; }
    }

    public static class DirectTouchEvents
    {
        // Exact Cinderbox.Game.Input.DirectTouchEvents signatures verified against SoManyElements & SoManyToolbars!
        // Queued from Android UI thread and drained cleanly on the MonoGame Game Thread inside UpdateControlInput!
        public static event Action<int, int>? Began;
        public static event Action<int, int, int>? Held;
        public static event Action<int, int, int>? Ended;

        private readonly record struct QueuedTouch(int Kind, int X, int Y, int ElapsedMs); // 0=Began, 1=Held, 2=Ended
        private static readonly ConcurrentQueue<QueuedTouch> Queue = new();

        internal static void EnqueueBegan(int screenX, int screenY) => Queue.Enqueue(new(0, screenX, screenY, 0));
        internal static void EnqueueHeld(int screenX, int screenY, int elapsedMs) => Queue.Enqueue(new(1, screenX, screenY, elapsedMs));
        internal static void EnqueueEnded(int screenX, int screenY, int elapsedMs) => Queue.Enqueue(new(2, screenX, screenY, elapsedMs));

        internal static void DrainOnGameThread()
        {
            while (Queue.TryDequeue(out var ev))
            {
                try
                {
                    switch (ev.Kind)
                    {
                        case 0: Began?.Invoke(ev.X, ev.Y); break;
                        case 1: Held?.Invoke(ev.X, ev.Y, ev.ElapsedMs); break;
                        case 2: Ended?.Invoke(ev.X, ev.Y, ev.ElapsedMs); break;
                    }
                }
                catch { }
            }
        }
    }

    public static class FontHelper
    {
        public static void EnsureLoaded(GraphicsDevice? device = null) { }

        public static Vector2 MeasureString(string text, float scale = 1f)
        {
            if (string.IsNullOrEmpty(text)) return Vector2.Zero;
            return new Vector2(text.Length * 12f * scale, 22f * scale);
        }

        public static void DrawString(SpriteBatch? spriteBatch, string text, Vector2 position, Color color, float scale = 1f)
        {
            // Fallback stub for BetterKeyboard CJK probe; standard Latin/UI renders via Stardew's SpriteFonts.
        }
    }
}

namespace Cinderbox.Game.Mobile.Hooks
{
    public static class MobileInputHook
    {
        private static readonly List<Func<bool>> PreInputHandlers = new();
        private static readonly List<Func<bool>> PostScreenMenusBoolHandlers = new();
        private static readonly List<Action<SpriteBatch>> PostScreenMenusDrawHandlers = new();
        private static readonly object Sync = new();

        public static void AddSimplePreInputHandler(Func<bool> handler)
        {
            if (handler == null) return;
            lock (Sync)
            {
                if (!PreInputHandlers.Contains(handler))
                    PreInputHandlers.Add(handler);
            }
        }

        // Exact signature used by SoManyElements & SoManyToolbars
        public static void AddSimplePostScreenMenusHandler(Func<bool> handler)
        {
            if (handler == null) return;
            lock (Sync)
            {
                if (!PostScreenMenusBoolHandlers.Contains(handler))
                    PostScreenMenusBoolHandlers.Add(handler);
            }
        }

        public static void AddSimplePostScreenMenusHandler(Action<SpriteBatch> handler)
        {
            if (handler == null) return;
            lock (Sync)
            {
                if (!PostScreenMenusDrawHandlers.Contains(handler))
                    PostScreenMenusDrawHandlers.Add(handler);
            }
        }

        internal static bool InvokePreInput()
        {
            Func<bool>[] snapshot;
            lock (Sync) snapshot = PreInputHandlers.ToArray();
            foreach (var h in snapshot)
            {
                try { if (h()) return true; } catch { }
            }
            return false;
        }

        internal static bool InvokePostScreenMenusInput()
        {
            Func<bool>[] snapshot;
            lock (Sync) snapshot = PostScreenMenusBoolHandlers.ToArray();
            foreach (var h in snapshot)
            {
                try { if (h()) return true; } catch { }
            }
            return false;
        }

        internal static void InvokePostScreenMenus(SpriteBatch spriteBatch)
        {
            Action<SpriteBatch>[] snapshot;
            lock (Sync) snapshot = PostScreenMenusDrawHandlers.ToArray();
            foreach (var h in snapshot)
            {
                try { h(spriteBatch); } catch { }
            }
        }
    }
}

namespace Cinderbox.Game.Mobile
{
    public sealed class PinchZoom
    {
        public static PinchZoom Instance { get; } = new();
        public bool Pinching { get; set; }
    }

    public sealed class VirtualJoypad
    {
        public static VirtualJoypad Instance { get; } = new();

        private readonly ConcurrentDictionary<string, Rectangle> _exclusionZones = new();

        public bool TouchingJoystickOrButton => joystickHeld || buttonAHeld || buttonBHeld;
        public bool joystickHeld;
        public bool buttonAHeld;
        public bool buttonBHeld;

        public Vector2 _cachedButtonACenter;
        public Vector2 _cachedButtonBCenter;
        public float _cachedButtonAScale = 1f;
        public float _cachedButtonBScale = 1f;
        public float _buttonAIdleAlpha = 0.65f;
        public float _buttonAPressedAlpha = 0.95f;
        public float _buttonBIdleAlpha = 0.65f;
        public float _buttonBPressedAlpha = 0.95f;

        public void SetUIExclusionZone(string id, Rectangle bounds)
        {
            if (!string.IsNullOrEmpty(id))
                _exclusionZones[id] = bounds;
        }

        public void RemoveUIExclusionZone(string id)
        {
            if (!string.IsNullOrEmpty(id))
                _exclusionZones.TryRemove(id, out _);
        }

        public bool IsPointInExclusionZone(int x, int y)
        {
            foreach (var rect in _exclusionZones.Values)
            {
                if (rect.Contains(x, y)) return true;
            }
            return false;
        }

        // Patched by SoManyButtons for HD virtual button skins when active (matching Cinderbox signature)
        public void DrawControls(SpriteBatch spriteBatch, float baseLayer = 0.8f)
        {
            // Default controls are rendered smoothly by Valley Duo's native Android VirtualJoypadOverlay;
            // SoManyButtons can still prefix/override this hook seamlessly when virtual buttons are enabled.
        }
    }

    public static class Game1Compat
    {
        private static string _controlStyle = "TapToMove";
        private static readonly Dictionary<string, string> RegisteredStyles = new(StringComparer.OrdinalIgnoreCase)
        {
            ["TapToMove"] = "Tap to Move",
            ["VirtualJoypad"] = "Virtual Joypad",
            ["Hybrid"] = "Tap + Joypad",
            ["ControllerOnly"] = "Controller Only"
        };

        public static VirtualJoypad virtualJoypad => VirtualJoypad.Instance;

        public static event Action<string>? ControlStyleChanged;

        public static string ControlStyle
        {
            get
            {
                // Keep CinderTap active in ControllerOnly & Hybrid modes too so handheld players can
                // freely tap the screen (CinderTap, menus, Rearrange HUD) while playing with controller!
                if (_controlStyle.Equals("ControllerOnly", StringComparison.OrdinalIgnoreCase)
                    || _controlStyle.Equals("Hybrid", StringComparison.OrdinalIgnoreCase))
                    return "TapToMove";
                return _controlStyle;
            }
            set
            {
                if (string.IsNullOrWhiteSpace(value)) return;
                if (string.Equals(_controlStyle, value, StringComparison.OrdinalIgnoreCase)) return;
                _controlStyle = value;
                try
                {
                    ConfigManager.Current.ControlStyle = value;
                    ConfigManager.Save();
                }
                catch { }
                ControlStyleChanged?.Invoke(ControlStyle);
            }
        }

        public static void RegisterControlStyle(string id, string label)
        {
            if (!string.IsNullOrWhiteSpace(id))
                RegisteredStyles[id] = string.IsNullOrWhiteSpace(label) ? id : label;
        }

        public static IReadOnlyDictionary<string, string> GetRegisteredStyles() => RegisteredStyles;

        internal static void InitializeFromConfig()
        {
            _controlStyle = string.IsNullOrWhiteSpace(ConfigManager.Current.ControlStyle)
                ? "TapToMove"
                : ConfigManager.Current.ControlStyle;
        }
    }
}
