using System;
using System.Collections.Concurrent;
using Cinderbox.Game.Input;
using Cinderbox.Game.Mobile.Hooks;
using Microsoft.Xna.Framework.Input;

namespace ValleyDuo.GameHost;

/// <summary>
/// Turns one finger on the top screen into what Stardew and its mods understand.
///
/// Android reports touches on its own thread and at its own pace; the game reads its input once per tick. So the UI
/// thread only ever queues samples (<see cref="Down"/>, <see cref="Move"/>, <see cref="Up"/>, <see cref="Cancel"/>),
/// and <see cref="Pump"/> plays them back on the game thread, right before the game reads the mouse. Pump has to run on
/// every tick, menus included: Game1.UpdateControlInput does NOT run while a menu is open, so it can't live there.
///
/// Each touch goes through the same steps:
///   1. the cursor moves to the finger (one tick, so menus see it hovering first, like a real mouse);
///   2. mods get the first say through DirectTouchEvents (this is how SoManyToolbars' Rearrange HUD works);
///   3. if no mod took it, the left mouse button goes down there, and up again when the finger lifts.
/// A touch belongs to a mod or to the mouse, never to both, so nothing is clicked twice.
///
/// Afterwards the cursor stays where the finger left it until the controller (or a real mouse) moves it.
/// </summary>
internal static class TouchBridge
{
    private enum Kind : byte { Down, Move, Up, Cancel, PinchStart, Pinch }
    private readonly record struct Sample(Kind Kind, float X, float Y, long At);

    private enum Stage : byte { Idle, Hover, Mouse, Mod }

    /// <summary>Ticks a press lasts at least. A quick tap can start and end between two ticks; the game would never see it.</summary>
    private const int MinHeldTicks = 2;
    /// <summary>Taps made while the game was frozen (loading, saving) are dropped instead of all landing at once.</summary>
    private const int StaleAfterMs = 750;
    private const int SplitAfterMs = 380;
    private const float PinchScrollStep = 25f;

    private static readonly ConcurrentQueue<Sample> Queue = new();

    private static Stage _stage;
    private static float _x, _y, _downX, _downY;
    private static long _downAt;
    private static int _heldTicks;
    private static bool _splitAllowed, _splitting, _ignoring;
    private static float _pinchFrom = 1f, _pinchScrollAt;
    private static float? _pinchZoom;

    // ---------- set up by the host ----------

    /// <summary>True while an open menu has stacks that can be split by holding.</summary>
    internal static Func<bool>? CanSplit;
    /// <summary>Size of the game's picture in pixels, which is what mouse positions are measured in.</summary>
    internal static Func<(int Width, int Height)>? GameSize;
    /// <summary>Makes the real mouse's wheel match, so letting go of the virtual one doesn't scroll back.</summary>
    internal static Action<int>? SetRealScrollWheel;
    /// <summary>The game's zoom, 1 being normal, or null while a menu is open that can't be zoomed.</summary>
    internal static Func<float?>? GetZoom;
    internal static Action<float>? SetZoom;
    /// <summary>How far a finger may wander and still count as holding still.</summary>
    internal static float HoldSlop = 40f;

    // ---------- Android UI thread ----------

    private static volatile int _viewWidth, _viewHeight;

    internal static void SetViewSize(int width, int height) { _viewWidth = width; _viewHeight = height; }

    internal static void Down(float x, float y) => Queue.Enqueue(new(Kind.Down, x, y, Environment.TickCount64));
    internal static void Move(float x, float y) => Queue.Enqueue(new(Kind.Move, x, y, Environment.TickCount64));
    internal static void Up(float x, float y) => Queue.Enqueue(new(Kind.Up, x, y, Environment.TickCount64));
    internal static void Cancel() => Queue.Enqueue(new(Kind.Cancel, 0f, 0f, Environment.TickCount64));
    /// <param name="distance">Between the two fingers, in pixels.</param>
    internal static void PinchStart(float distance) => Queue.Enqueue(new(Kind.PinchStart, distance, 0f, Environment.TickCount64));
    internal static void Pinch(float distance) => Queue.Enqueue(new(Kind.Pinch, distance, 0f, Environment.TickCount64));

    // ---------- game thread ----------

    /// <summary>False when there is nothing to do, which is nearly always while playing with the controller.</summary>
    internal static bool HasWork => _stage != Stage.Idle || VirtualMouse.IsActive || !Queue.IsEmpty;

    /// <summary>Call once per game tick, before the game reads the mouse.</summary>
    internal static void Pump()
    {
        bool pressed = false, released = false;
        if (_stage == Stage.Hover) { Press(); pressed = true; }
        else if (_stage != Stage.Idle) _heldTicks++;

        while (Queue.TryPeek(out var s))
        {
            // One touch at a time: the button has to be seen up for a tick before it can go down again.
            if (s.Kind == Kind.Down && (_stage != Stage.Idle || released)) break;
            if (s.Kind is Kind.Up or Kind.Cancel && _stage != Stage.Idle && _heldTicks < MinHeldTicks) break;
            Queue.TryDequeue(out _);

            if (s.Kind == Kind.Down)
            {
                _ignoring = Environment.TickCount64 - s.At > StaleAfterMs;
                if (_ignoring) continue;
                Hover(s);
                break;
            }
            if (s.Kind is Kind.PinchStart or Kind.Pinch) PinchTo(s.X, s.Kind == Kind.PinchStart);
            else if (_ignoring || _stage == Stage.Idle)
            {
                if (s.Kind != Kind.Move) _ignoring = false;
            }
            else if (s.Kind == Kind.Move) SetFinger(s.X, s.Y);
            else
            {
                if (s.Kind == Kind.Up) SetFinger(s.X, s.Y);
                Release();
                released = true;
            }
        }

        if (_stage is Stage.Mouse or Stage.Mod && !pressed) Hold();
        else if (_stage == Stage.Idle && !released) LetControllerTakeOver();
    }

    /// <summary>Zooms the game's own picture. In menus, which have none, a pinch scrolls instead. Never the wheel while
    /// playing: there it switches to another tool.</summary>
    private static void PinchTo(float distance, bool start)
    {
        if (start)
        {
            _pinchFrom = MathF.Max(1f, distance);
            _pinchScrollAt = distance;
            _pinchZoom = GetZoom?.Invoke();
        }
        else if (_pinchZoom is float from)
        {
            // The menu may have opened or closed since the pinch began. Then it does nothing more.
            if (GetZoom?.Invoke() is float now && ZoomAfterPinch(from, distance / _pinchFrom) is var zoom && MathF.Abs(zoom - now) > 0.01f)
                SetZoom?.Invoke(zoom);
        }
        else if (GetZoom?.Invoke() == null && MathF.Abs(distance - _pinchScrollAt) > PinchScrollStep)
        {
            Activate();
            VirtualMouse.ScrollWheelValue += distance > _pinchScrollAt ? 120 : -120;
            _pinchScrollAt = distance;
        }
    }

    /// <summary>In steps of 5% between 75% and 200%, the same as the game's own zoom buttons.</summary>
    internal static float ZoomAfterPinch(float from, float ratio) => Math.Clamp(MathF.Round(from * ratio * 20f) / 20f, 0.75f, 2f);

    private static void Hover(Sample s)
    {
        SetFinger(s.X, s.Y);
        _downX = _x; _downY = _y;
        _downAt = s.At;
        _heldTicks = 0;
        _splitting = _splitAllowed = false;
        MenuHoldDriver.Active = false;
        Activate();
        VirtualMouse.LeftButton = VirtualMouse.RightButton = ButtonState.Released;
        VirtualMouse.IsUITouchActive = true;
        MoveCursor();
        _stage = Stage.Hover;
    }

    private static void Press()
    {
        DirectTouchEvents.RaiseBegan((int)_downX, (int)_downY);
        // A mod that took the touch says so here (its own contract with Cinderbox).
        if (MobileInputHook.InvokePostScreenMenusInput()) { _stage = Stage.Mod; return; }
        _stage = Stage.Mouse;
        _splitAllowed = CanSplit?.Invoke() ?? false;
        VirtualMouse.LeftButton = ButtonState.Pressed;
    }

    private static void Hold()
    {
        MoveCursor();
        long held = Environment.TickCount64 - _downAt;
        DirectTouchEvents.RaiseHeld((int)_x, (int)_y, (int)held);
        if (_stage != Stage.Mouse || !_splitAllowed || _splitting) return;
        if (MathF.Abs(_x - _downX) + MathF.Abs(_y - _downY) > HoldSlop) { _splitAllowed = false; return; }
        if (held < SplitAfterMs || !(CanSplit?.Invoke() ?? false)) return;
        _splitting = true;
        MenuHoldDriver.Active = true;
        VirtualMouse.LeftButton = ButtonState.Released;
        VirtualMouse.RightButton = ButtonState.Pressed;
    }

    private static void Release()
    {
        MoveCursor();
        VirtualMouse.LeftButton = VirtualMouse.RightButton = ButtonState.Released;
        VirtualMouse.IsUITouchActive = false;
        MenuHoldDriver.Active = false;
        _splitting = false;
        _stage = Stage.Idle;
        DirectTouchEvents.RaiseEnded((int)_x, (int)_y, (int)(Environment.TickCount64 - _downAt));
    }

    /// <summary>
    /// With no finger down, the virtual mouse only keeps the cursor where it was let go. The game moves the real one
    /// whenever the stick or D-pad moves the cursor (Mouse.SetPosition), so the moment that differs, the finger's turn
    /// is over. No guessing from key codes or stick dead zones.
    /// </summary>
    private static void LetControllerTakeOver()
    {
        if (!VirtualMouse.IsActive) return;
        VirtualMouse.IsActive = false;
        var real = Mouse.GetState();
        if (real.X == VirtualMouse.X && real.Y == VirtualMouse.Y && !Mouse.HadPhysicalMouseEventThisFrame)
        {
            VirtualMouse.IsActive = true;
            return;
        }
        if (real.ScrollWheelValue != VirtualMouse.ScrollWheelValue) SetRealScrollWheel?.Invoke(VirtualMouse.ScrollWheelValue);
    }

    private static void Activate()
    {
        if (VirtualMouse.IsActive) return;
        var real = Mouse.GetState();
        VirtualMouse.X = real.X;
        VirtualMouse.Y = real.Y;
        VirtualMouse.ScrollWheelValue = real.ScrollWheelValue;
        VirtualMouse.LeftButton = VirtualMouse.RightButton = ButtonState.Released;
        VirtualMouse.IsActive = true;
    }

    private static void MoveCursor()
    {
        VirtualMouse.X = (int)_x;
        VirtualMouse.Y = (int)_y;
        Mouse.SetPosition((int)_x, (int)_y);
    }

    private static void SetFinger(float x, float y)
    {
        int vw = _viewWidth, vh = _viewHeight;
        // Nearly always the same size, and then a round trip through a division would only lose a pixel.
        if (vw > 0 && vh > 0 && GameSize?.Invoke() is (int w, int h) && w > 0 && h > 0 && (w != vw || h != vh))
        {
            x = x * w / vw;
            y = y * h / vh;
        }
        _x = MathF.Max(0f, x);
        _y = MathF.Max(0f, y);
    }
}
