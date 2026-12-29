using System;
using System.Collections.Generic;
using Android.Content;
using Android.Graphics;
using Android.Views;
using Cinderbox.Game.Mobile;
using Microsoft.Xna.Framework.Input;
using ValleyDuo.Services;

namespace ValleyDuo.GameHost;

/// <summary>
/// Watches every touch on the game's screen from above the MonoGame surface. Fingers on the Virtual Joypad drive
/// MonoGame's VirtualGamePad; the first finger anywhere else goes to <see cref="TouchBridge"/>, which clicks for it;
/// two fingers pinch to zoom.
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

    // Touch state
    private int _stickPointerId = -1;
    private float _stickOffsetX, _stickOffsetY;
    private readonly Dictionary<int, string> _buttonPointers = new();

    // The finger that acts as the mouse, and the pinch that can take over from it
    private int _pointerId = -1;
    private bool _pinching;
    private bool _loggedTouch;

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
    /// Called from GameActivity.DispatchTouchEvent, so it sees every event whichever view is underneath.
    /// Returns true when the event is used up (Virtual Joypad, pinch, adjusting controls).
    /// </summary>
    public bool ProcessDispatchTouchEvent(MotionEvent? e)
    {
        if (e == null || Width <= 0 || Height <= 0) return false;
        if (!_loggedTouch) { _loggedTouch = true; LogTouch(e); }

        // A real mouse is MonoGame's to handle. Ask the same way it does, touchscreen first: some panels report
        // themselves as touchscreen AND mouse, and if we call that a mouse while MonoGame calls it a touch, nobody
        // passes it on and the screen is dead.
        bool isTouch = (e.Source & InputSourceType.Touchscreen) == InputSourceType.Touchscreen;
        if (!isTouch && ((e.Source & InputSourceType.Mouse) == InputSourceType.Mouse || e.GetToolType(0) == MotionEventToolType.Mouse))
            return false;

        var action = e.ActionMasked;
        int idx = e.ActionIndex;
        int pointerId = e.GetPointerId(idx);
        float x = e.GetX(idx);
        float y = e.GetY(idx);

        // Adjust mode: let user drag joystick or buttons
        if (IsAdjustMode)
            return HandleAdjustTouch((int)action, x, y);

        // The first finger of a new touch: nothing from an earlier one can still be down.
        if (action == MotionEventActions.Down) LetGo();
        TouchBridge.SetViewSize(Width, Height);
        TouchBridge.HoldSlop = 16f * (Resources?.DisplayMetrics?.Density ?? 2.5f);

        // Hidden while a finger was on it, because a controller was plugged in: that finger can't let go any more.
        if (!ShouldDrawJoypad && (_stickPointerId >= 0 || _buttonPointers.Count > 0)) ReleaseJoypad();

        // Check Virtual Joypad hit-testing if joypad is visible
        if (ShouldDrawJoypad && HandleJoypadTouch(e, (int)action, pointerId, x, y))
        {
            Invalidate();
            // One move event carries all fingers: the one that is the mouse may have moved as well.
            if (action != MotionEventActions.Move && action != MotionEventActions.Cancel) return true;
            RoutePointer(e, action, pointerId, x, y);
            return true;
        }

        return RoutePointer(e, action, pointerId, x, y);
    }

    private bool RoutePointer(MotionEvent e, MotionEventActions action, int pointerId, float x, float y)
    {
        switch (action)
        {
            case MotionEventActions.Down:
            case MotionEventActions.PointerDown:
                if (_pinching) return true;
                if (_pointerId < 0)
                {
                    // Also the second finger down, when the first is on the Virtual Joypad.
                    _pointerId = pointerId;
                    TouchBridge.Down(x, y);
                    return false;
                }
                if (ConfigManager.Current.EnablePinchZoom && e.PointerCount == 2 && _stickPointerId < 0 && _buttonPointers.Count == 0)
                {
                    // The first finger was a click until now.
                    TouchBridge.Cancel();
                    _pointerId = -1;
                    _pinching = true;
                    TouchBridge.PinchStart(Distance(e.GetX(0), e.GetY(0), e.GetX(1), e.GetY(1)));
                    PinchZoom.Instance.Pinching = true;
                    return true;
                }
                return false;

            case MotionEventActions.Move:
                if (_pinching)
                {
                    if (e.PointerCount < 2) return true;
                    TouchBridge.Pinch(Distance(e.GetX(0), e.GetY(0), e.GetX(1), e.GetY(1)));
                    return true;
                }
                int at = _pointerId >= 0 ? e.FindPointerIndex(_pointerId) : -1;
                if (at >= 0) TouchBridge.Move(e.GetX(at), e.GetY(at));
                return false;

            case MotionEventActions.Up:
            case MotionEventActions.PointerUp:
                if (_pinching)
                {
                    // The fingers of a pinch never lift together. Whichever goes first ends it, and the one left
                    // behind does nothing more, so the cursor can't jump to it.
                    ForgetPointer();
                    return true;
                }
                if (pointerId == _pointerId)
                {
                    _pointerId = -1;
                    TouchBridge.Up(x, y);
                }
                return false;

            case MotionEventActions.Cancel:
                ForgetPointer();
                return false;
        }
        return false;
    }

    /// <summary>Lets go of everything, the Virtual Joypad too, for when Android takes the touch away or the game is paused.</summary>
    public void LetGo()
    {
        ForgetPointer();
        if (_stickPointerId >= 0 || _buttonPointers.Count > 0) ReleaseJoypad();
    }

    private void ReleaseJoypad()
    {
        _stickPointerId = -1;
        _stickOffsetX = _stickOffsetY = 0f;
        VirtualJoypad.Instance.joystickHeld = false;
        VirtualGamePad.LeftStick = Microsoft.Xna.Framework.Vector2.Zero;
        _buttonPointers.Clear();
        SyncButtons();
        Invalidate();
    }

    private void ForgetPointer()
    {
        if (_pointerId >= 0) TouchBridge.Cancel();
        _pointerId = -1;
        _pinching = false;
        PinchZoom.Instance.Pinching = false;
    }

    /// <summary>Notes how this device reports touches, once per session: the first thing to look at if a screen won't respond.</summary>
    private void LogTouch(MotionEvent e)
    {
        try
        {
            string line = $"{DateTime.Now:O} {Android.OS.Build.Manufacturer} {Android.OS.Build.Model}: source=0x{(int)e.Source:X} tool={e.GetToolType(0)} " +
                $"at {e.GetX():0},{e.GetY():0} of {Width}x{Height}, display {Display?.DisplayId}, controls {ConfigManager.Current.ControlStyle}";
            Android.Util.Log.Info("ValleyDuo.Touch", line);
            System.IO.File.WriteAllText(System.IO.Path.Combine(AppPaths.Logs, "touch-info.txt"), line);
        }
        catch { }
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
