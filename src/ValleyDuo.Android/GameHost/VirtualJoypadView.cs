using System;
using System.Collections.Generic;
using Android.Content;
using Android.Graphics;
using Android.OS;
using Android.Views;
using Cinderbox.Game.Input;
using Cinderbox.Game.Mobile;
using Microsoft.Xna.Framework.Input;
using ValleyDuo.Services;

namespace ValleyDuo.GameHost;

/// <summary>
/// Unified Android touch-to-mouse, hold-to-split, pinch-zoom, and customizable Virtual Joypad overlay
/// mounted above the MonoGame surface. Writes directly to MonoGame's VirtualMouse & VirtualGamePad
/// and syncs with CinderboxCompatBridge so CinderTap, SoManyButtons, and Cinderbox Essentials work natively.
/// Auto-hides virtual controls whenever a physical handheld gamepad is detected.
/// </summary>
public sealed class VirtualJoypadOverlayView : View
{
    private readonly Paint _ringPaint = new(PaintFlags.AntiAlias);
    private readonly Paint _knobPaint = new(PaintFlags.AntiAlias);
    private readonly Paint _btnFillPaint = new(PaintFlags.AntiAlias);
    private readonly Paint _btnPressedPaint = new(PaintFlags.AntiAlias);
    private readonly Paint _btnStrokePaint = new(PaintFlags.AntiAlias);
    private readonly Paint _labelPaint = new(PaintFlags.AntiAlias);

    private readonly Handler _uiHandler = new(Looper.MainLooper!);

    // Touch state
    private int _stickPointerId = -1;
    private float _stickOffsetX, _stickOffsetY;
    private readonly Dictionary<int, string> _buttonPointers = new();

    // Touch-to-mouse & Hold-to-split tracking (Cinderbox 0.8.1 same-slot guard!)
    private int _mousePointerId = -1;
    private float _mouseDownX, _mouseDownY;
    private long _directTouchDownMs;
    private bool _holdSplitTriggered;
    private Java.Lang.Runnable? _holdSplitRunnable;
    private Java.Lang.Runnable? _releaseMouseRunnable;
    private float _pinchStartDist;

    public bool IsTouchMouseDown => _mousePointerId >= 0;

    /// <summary>Detects built-in handheld gamepads (Retroid Pocket Duo, Odin, etc.) or Bluetooth/USB controllers immediately.</summary>
    public static bool HasPhysicalGamepadAttached()
    {
        try
        {
            if (VirtualGamePad.HasPhysicalGamePad) return true;
            var ids = InputDevice.GetDeviceIds();
            if (ids == null) return false;
            foreach (int id in ids)
            {
                var dev = InputDevice.GetDevice(id);
                if (dev == null || dev.IsVirtual) continue;
                var src = dev.Sources;
                if (src.HasFlag(InputSourceType.Gamepad) || src.HasFlag(InputSourceType.Joystick))
                    return true;
            }
        }
        catch { }
        return false;
    }

    public static bool ShouldShowVirtualButtonsNow()
    {
        var cfg = ConfigManager.Current;
        var style = cfg.ControlStyle ?? "ControllerOnly";
        if (style.Equals("ControllerOnly", StringComparison.OrdinalIgnoreCase)
            || style.Equals("TapToMove", StringComparison.OrdinalIgnoreCase))
            return false;
        if (cfg.AutoHideJoypadWithController && (VirtualGamePad.HasPhysicalGamePad || PhysicalGamepadDetected))
            return false;
        return cfg.ShowVirtualJoypad
            || style.Equals("VirtualJoypad", StringComparison.OrdinalIgnoreCase)
            || style.Equals("Hybrid", StringComparison.OrdinalIgnoreCase);
    }

    // Interactive Adjust Mode (drag controls to reposition)
    public bool IsAdjustMode { get; set; }
    public static bool PhysicalGamepadDetected { get; set; }
    private string? _draggingControl;

    public VirtualJoypadOverlayView(Context context) : base(context)
    {
        Focusable = false;
        Clickable = false;

        _ringPaint.SetStyle(Paint.Style.Stroke);
        _ringPaint.StrokeWidth = 4f;

        _knobPaint.SetStyle(Paint.Style.Fill);
        _btnFillPaint.SetStyle(Paint.Style.Fill);
        _btnPressedPaint.SetStyle(Paint.Style.Fill);

        _btnStrokePaint.SetStyle(Paint.Style.Stroke);
        _btnStrokePaint.StrokeWidth = 3f;

        _labelPaint.TextAlign = Paint.Align.Center;
        _labelPaint.FakeBoldText = true;
    }

    private bool ShouldDrawJoypad => IsAdjustMode || ShouldShowVirtualButtonsNow();

    protected override void OnDraw(Canvas canvas)
    {
        base.OnDraw(canvas);
        if (!ShouldDrawJoypad || Width <= 0 || Height <= 0) return;

        var cfg = ConfigManager.Current;
        int alpha = (int)Math.Clamp(cfg.JoypadOpacity * 255f, 40, 235);
        float density = Resources?.DisplayMetrics?.Density ?? 2.5f;

        _ringPaint.Color = Color.Argb(alpha, 245, 234, 216);
        _knobPaint.Color = Color.Argb(Math.Min(255, alpha + 40), 223, 152, 65);
        _btnFillPaint.Color = Color.Argb(alpha / 2, 34, 29, 24);
        _btnPressedPaint.Color = Color.Argb(Math.Min(255, alpha + 50), 223, 152, 65);
        _btnStrokePaint.Color = Color.Argb(alpha, 245, 234, 216);
        _labelPaint.Color = Color.Argb(Math.Min(255, alpha + 60), 245, 234, 216);
        _labelPaint.TextSize = 16f * density;

        // Analog Stick
        var (sx, sy, sr) = GetControlCircle(cfg.JoystickPos, 56f * density);
        canvas.DrawCircle(sx, sy, sr, _btnFillPaint);
        canvas.DrawCircle(sx, sy, sr, _ringPaint);
        canvas.DrawCircle(sx + _stickOffsetX, sy + _stickOffsetY, sr * 0.44f, _knobPaint);

        // Action Buttons (A = Tool, B = Action, X = Use, Y = Menu)
        DrawButton(canvas, "A", cfg.ButtonAPos, 30f * density, VirtualJoypad.Instance.buttonAHeld);
        DrawButton(canvas, "B", cfg.ButtonBPos, 30f * density, VirtualJoypad.Instance.buttonBHeld);
        DrawButton(canvas, "X", cfg.ButtonXPos, 26f * density, _buttonPointers.ContainsValue("X"));
        DrawButton(canvas, "Y", cfg.ButtonYPos, 26f * density, _buttonPointers.ContainsValue("Y"));

        // Sync cached button geometry to CinderboxCompatBridge for SoManyButtons
        var (ax, ay, _) = GetControlCircle(cfg.ButtonAPos, 30f * density);
        var (bx, by, _) = GetControlCircle(cfg.ButtonBPos, 30f * density);
        VirtualJoypad.Instance._cachedButtonACenter = new Microsoft.Xna.Framework.Vector2(ax, ay);
        VirtualJoypad.Instance._cachedButtonBCenter = new Microsoft.Xna.Framework.Vector2(bx, by);
        VirtualJoypad.Instance._cachedButtonAScale = cfg.ButtonAPos.Scale;
        VirtualJoypad.Instance._cachedButtonBScale = cfg.ButtonBPos.Scale;

        if (IsAdjustMode)
        {
            _labelPaint.TextSize = 14f * density;
            canvas.DrawText("Drag controls to reposition — tap Done when finished", Width / 2f, 36f * density, _labelPaint);
        }
    }

    private void DrawButton(Canvas canvas, string label, VirtualControlPosition pos, float baseRadius, bool pressed)
    {
        var (cx, cy, r) = GetControlCircle(pos, baseRadius);
        canvas.DrawCircle(cx, cy, r, pressed ? _btnPressedPaint : _btnFillPaint);
        canvas.DrawCircle(cx, cy, r, _btnStrokePaint);
        float textY = cy - (_labelPaint.Descent() + _labelPaint.Ascent()) / 2f;
        canvas.DrawText(label, cx, textY, _labelPaint);
    }

    private (float X, float Y, float Radius) GetControlCircle(VirtualControlPosition pos, float baseRadius)
        => (pos.NormalizedX * Width, pos.NormalizedY * Height, baseRadius * Math.Clamp(pos.Scale, 0.5f, 1.8f));

    /// <summary>
    /// Called from GameActivity.DispatchTouchEvent so we observe EVERY DOWN/MOVE/UP/POINTER event
    /// reliably without ever breaking underlying MonoGameAndroidGameView touch delivery.
    /// Returns true ONLY when the Virtual Joypad (or Adjust Mode) consumed the event.
    /// </summary>
    public bool ProcessDispatchTouchEvent(MotionEvent? e)
    {
        if (e == null || Width <= 0 || Height <= 0) return false;

        // Forward physical mouse touches directly to MonoGame
        if (e.Source.HasFlag(InputSourceType.Mouse))
            return false;

        int action = (int)e.ActionMasked;
        int idx = e.ActionIndex;
        int pointerId = e.GetPointerId(idx);
        float x = e.GetX(idx);
        float y = e.GetY(idx);

        // Adjust mode: let user drag joystick or buttons
        if (IsAdjustMode)
            return HandleAdjustTouch(action, x, y);

        // Forward direct touch events in exact Cinderbox signature: Began(sx, sy), Held(sx, sy, elapsedMs), Ended(sx, sy, elapsedMs)
        // Used by SoManyElements (Rearrange HUD) and SoManyToolbars!
        int sx = (int)MathF.Round(x);
        int sy = (int)MathF.Round(y);
        if (action == (int)MotionEventActions.Down)
        {
            _directTouchDownMs = SystemClock.UptimeMillis();
            DirectTouchEvents.RaiseBegan(sx, sy);
        }
        else if (action == (int)MotionEventActions.Move)
        {
            int elapsed = (int)Math.Max(0, SystemClock.UptimeMillis() - _directTouchDownMs);
            DirectTouchEvents.RaiseHeld(sx, sy, elapsed);
        }
        else if (action == (int)MotionEventActions.Up || action == (int)MotionEventActions.Cancel)
        {
            int elapsed = (int)Math.Max(0, SystemClock.UptimeMillis() - _directTouchDownMs);
            DirectTouchEvents.RaiseEnded(sx, sy, elapsed);
        }

        // Two-finger pinch detection for CarpenterTouch / ZoomRange
        if (ConfigManager.Current.EnablePinchZoom && e.PointerCount == 2 && _stickPointerId < 0 && _buttonPointers.Count == 0)
        {
            float dist = Distance(e.GetX(0), e.GetY(0), e.GetX(1), e.GetY(1));
            if (action == (int)MotionEventActions.PointerDown)
            {
                _pinchStartDist = dist;
                PinchZoom.Instance.Pinching = true;
                CancelHoldSplit();
                return true;
            }
            if (action == (int)MotionEventActions.Move && PinchZoom.Instance.Pinching)
            {
                float delta = dist - _pinchStartDist;
                if (Math.Abs(delta) > 25f)
                {
                    VirtualMouse.ScrollWheelValue += delta > 0 ? 120 : -120;
                    _pinchStartDist = dist;
                }
                return true;
            }
        }
        if (e.PointerCount < 2 && PinchZoom.Instance.Pinching)
            PinchZoom.Instance.Pinching = false;

        // Check Virtual Joypad hit-testing if joypad is visible
        if (ShouldDrawJoypad)
        {
            bool handledByJoypad = HandleJoypadTouch(e, action, pointerId, x, y);
            if (handledByJoypad)
            {
                Invalidate();
                return true;
            }
        }

        // Route cleanly to VirtualMouse (supports CinderTap, menus, shops, chests, hold-to-split!)
        // Returns false so MonoGameAndroidGameView also receives raw touch events for every MOVE/UP!
        HandleTouchToMouse(action, pointerId, x, y);
        return false;
    }

    public override bool OnTouchEvent(MotionEvent? e) => false;

    private bool HandleJoypadTouch(MotionEvent e, int action, int pointerId, float x, float y)
    {
        var cfg = ConfigManager.Current;
        float density = Resources?.DisplayMetrics?.Density ?? 2.5f;

        if (action == (int)MotionEventActions.Down || action == (int)MotionEventActions.PointerDown)
        {
            // Check analog stick
            var (sx, sy, sr) = GetControlCircle(cfg.JoystickPos, 56f * density);
            if (_stickPointerId < 0 && Distance(x, y, sx, sy) <= sr * 1.35f)
            {
                _stickPointerId = pointerId;
                VirtualJoypad.Instance.joystickHeld = true;
                UpdateStick(x - sx, y - sy, sr, cfg.JoystickSensitivity);
                return true;
            }

            // Check face buttons
            foreach (var (name, pos, rad) in new[]
            {
                ("A", cfg.ButtonAPos, 30f * density),
                ("B", cfg.ButtonBPos, 30f * density),
                ("X", cfg.ButtonXPos, 26f * density),
                ("Y", cfg.ButtonYPos, 26f * density),
            })
            {
                var (bx, by, br) = GetControlCircle(pos, rad);
                if (Distance(x, y, bx, by) <= br * 1.3f)
                {
                    _buttonPointers[pointerId] = name;
                    SyncButtons();
                    return true;
                }
            }
            return false;
        }

        if (action == (int)MotionEventActions.Move)
        {
            bool consumed = false;
            if (_stickPointerId >= 0)
            {
                int sIdx = e.FindPointerIndex(_stickPointerId);
                if (sIdx >= 0)
                {
                    var (sx, sy, sr) = GetControlCircle(cfg.JoystickPos, 56f * density);
                    UpdateStick(e.GetX(sIdx) - sx, e.GetY(sIdx) - sy, sr, cfg.JoystickSensitivity);
                    consumed = true;
                }
            }
            return consumed || _buttonPointers.Count > 0;
        }

        if (action == (int)MotionEventActions.Up || action == (int)MotionEventActions.PointerUp || action == (int)MotionEventActions.Cancel)
        {
            bool consumed = false;
            if (pointerId == _stickPointerId || action == (int)MotionEventActions.Cancel)
            {
                _stickPointerId = -1;
                _stickOffsetX = _stickOffsetY = 0f;
                VirtualJoypad.Instance.joystickHeld = false;
                VirtualGamePad.LeftStick = Microsoft.Xna.Framework.Vector2.Zero;
                consumed = true;
            }
            if (_buttonPointers.Remove(pointerId) || action == (int)MotionEventActions.Cancel)
            {
                if (action == (int)MotionEventActions.Cancel) _buttonPointers.Clear();
                SyncButtons();
                consumed = true;
            }
            UpdateVirtualGamePadActiveFlag();
            return consumed;
        }

        return false;
    }

    private void UpdateStick(float dx, float dy, float radius, float sensitivity)
    {
        float dist = MathF.Sqrt(dx * dx + dy * dy);
        if (dist > radius && dist > 0.001f)
        {
            dx = dx / dist * radius;
            dy = dy / dist * radius;
        }
        _stickOffsetX = dx;
        _stickOffsetY = dy;

        float nx = Math.Clamp((dx / radius) * sensitivity, -1f, 1f);
        float ny = Math.Clamp((-dy / radius) * sensitivity, -1f, 1f); // XNA Y+ is up
        if (MathF.Abs(nx) < 0.12f) nx = 0f;
        if (MathF.Abs(ny) < 0.12f) ny = 0f;

        VirtualGamePad.IsActive = true;
        VirtualGamePad.LeftStick = new Microsoft.Xna.Framework.Vector2(nx, ny);
    }

    private void SyncButtons()
    {
        Buttons mask = 0;
        bool aHeld = false, bHeld = false;
        foreach (var b in _buttonPointers.Values)
        {
            switch (b)
            {
                case "A": mask |= Buttons.A; aHeld = true; break;
                case "B": mask |= Buttons.B; bHeld = true; break;
                case "X": mask |= Buttons.X; break;
                case "Y": mask |= Buttons.Y; break;
            }
        }
        VirtualJoypad.Instance.buttonAHeld = aHeld;
        VirtualJoypad.Instance.buttonBHeld = bHeld;
        VirtualGamePad.Buttons = mask;
        UpdateVirtualGamePadActiveFlag();
    }

    private void UpdateVirtualGamePadActiveFlag()
    {
        VirtualGamePad.IsActive = _stickPointerId >= 0 || _buttonPointers.Count > 0;
    }

    private void HandleTouchToMouse(int action, int pointerId, float x, float y)
    {
        int ix = (int)x;
        int iy = (int)y;
        float density = Resources?.DisplayMetrics?.Density ?? 2.5f;

        if (action == (int)MotionEventActions.Down && _mousePointerId < 0)
        {
            CancelReleaseMouse();
            _mousePointerId = pointerId;
            _mouseDownX = x;
            _mouseDownY = y;
            _holdSplitTriggered = false;
            MenuHoldDriver.IsSplitActive = false;

            VirtualMouse.IsActive = true;
            VirtualMouse.IsUITouchActive = true;
            VirtualMouse.X = ix;
            VirtualMouse.Y = iy;
            VirtualMouse.LeftButton = ButtonState.Pressed;
            VirtualMouse.RightButton = ButtonState.Released;

            // Hold-to-split / attach-detach bait & tackle (Cinderbox 0.8.1: only activates if finger stays in same slot!)
            if (ConfigManager.Current.EnableHoldToSplit)
            {
                CancelHoldSplit();
                _holdSplitRunnable = new Java.Lang.Runnable(() =>
                {
                    if (_mousePointerId == pointerId)
                    {
                        _holdSplitTriggered = true;
                        MenuHoldDriver.IsSplitActive = true;
                        VirtualMouse.LeftButton = ButtonState.Released;
                        VirtualMouse.RightButton = ButtonState.Pressed;
                    }
                });
                _uiHandler.PostDelayed(_holdSplitRunnable, 340);
            }
        }
        else if (action == (int)MotionEventActions.Move && pointerId == _mousePointerId)
        {
            VirtualMouse.X = ix;
            VirtualMouse.Y = iy;
            // If finger moved outside the starting slot (>18dp), cancel hold-to-split!
            if (!_holdSplitTriggered && Distance(x, y, _mouseDownX, _mouseDownY) > 18f * density)
                CancelHoldSplit();
        }
        else if ((action == (int)MotionEventActions.Up || action == (int)MotionEventActions.Cancel) && pointerId == _mousePointerId)
        {
            CancelHoldSplit();
            _mousePointerId = -1;
            _holdSplitTriggered = false;
            MenuHoldDriver.IsSplitActive = false;
            VirtualMouse.X = ix;
            VirtualMouse.Y = iy;
            VirtualMouse.LeftButton = ButtonState.Released;
            VirtualMouse.RightButton = ButtonState.Released;
            VirtualMouse.IsUITouchActive = false;

            // After Stardew processes the release frame, hand mouse ownership cleanly back to gamepad/native mouse
            CancelReleaseMouse();
            _releaseMouseRunnable = new Java.Lang.Runnable(() =>
            {
                if (_mousePointerId < 0)
                    VirtualMouse.IsActive = false;
            });
            _uiHandler.PostDelayed(_releaseMouseRunnable, 120);
        }
    }

    public void YieldToPhysicalController()
    {
        if (_mousePointerId < 0)
        {
            CancelReleaseMouse();
            VirtualMouse.IsActive = false;
            VirtualMouse.IsUITouchActive = false;
        }
    }

    private void CancelReleaseMouse()
    {
        if (_releaseMouseRunnable != null)
        {
            _uiHandler.RemoveCallbacks(_releaseMouseRunnable);
            _releaseMouseRunnable = null;
        }
    }

    private void CancelHoldSplit()
    {
        if (_holdSplitRunnable != null)
        {
            _uiHandler.RemoveCallbacks(_holdSplitRunnable);
            _holdSplitRunnable = null;
        }
    }

    private bool HandleAdjustTouch(int action, float x, float y)
    {
        var cfg = ConfigManager.Current;
        float density = Resources?.DisplayMetrics?.Density ?? 2.5f;

        if (action == (int)MotionEventActions.Down)
        {
            foreach (var (id, pos, rad) in new[]
            {
                ("STICK", cfg.JoystickPos, 56f * density),
                ("A", cfg.ButtonAPos, 30f * density),
                ("B", cfg.ButtonBPos, 30f * density),
                ("X", cfg.ButtonXPos, 26f * density),
                ("Y", cfg.ButtonYPos, 26f * density)
            })
            {
                var (cx, cy, r) = GetControlCircle(pos, rad);
                if (Distance(x, y, cx, cy) <= r * 1.4f)
                {
                    _draggingControl = id;
                    return true;
                }
            }
            return true;
        }
        if (action == (int)MotionEventActions.Move && _draggingControl != null)
        {
            float nx = Math.Clamp(x / Width, 0.05f, 0.95f);
            float ny = Math.Clamp(y / Height, 0.12f, 0.92f);
            var target = _draggingControl switch
            {
                "STICK" => cfg.JoystickPos,
                "A" => cfg.ButtonAPos,
                "B" => cfg.ButtonBPos,
                "X" => cfg.ButtonXPos,
                "Y" => cfg.ButtonYPos,
                _ => null
            };
            if (target != null)
            {
                target.NormalizedX = nx;
                target.NormalizedY = ny;
                Invalidate();
            }
            return true;
        }
        if (action == (int)MotionEventActions.Up || action == (int)MotionEventActions.Cancel)
        {
            _draggingControl = null;
            ConfigManager.Save();
            return true;
        }
        return true;
    }

    private static float Distance(float x1, float y1, float x2, float y2)
    {
        float dx = x1 - x2, dy = y1 - y2;
        return MathF.Sqrt(dx * dx + dy * dy);
    }
}
