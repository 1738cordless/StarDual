using System;
using Android.Views;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;

namespace ValleyDuo.GameHost;

/// <summary>
/// Carries LT and RT from Android to the game. MonoGame loses a press now and then: it applies everything that happened
/// since the last tick at once, so a short press during a slow frame leaves no trace; it reads only the last of the
/// positions Android bundles together; and it reads only the BRAKE and GAS axes, so on a controller that reports its
/// triggers elsewhere any movement of a stick releases them.
/// Events come in on Android's UI thread and <see cref="Apply"/> runs on the game thread.
/// </summary>
internal static class TriggerBridge
{
    private static readonly object Sync = new();
    private static readonly TriggerLatch Left = new(), Right = new();
    private static bool _seen;

    internal static void OnKey(KeyEvent e)
    {
        if (e.KeyCode is not (Keycode.ButtonL2 or Keycode.ButtonR2) || !IsGamepad(e.Device)) return;
        if (e.Action is not (KeyEventActions.Down or KeyEventActions.Up)) return;
        lock (Sync)
        {
            _seen = true;
            (e.KeyCode == Keycode.ButtonL2 ? Left : Right).OnKey(e.Action == KeyEventActions.Down, e.EventTime);
        }
    }

    internal static void OnMotion(MotionEvent e)
    {
        if (e.ActionMasked != MotionEventActions.Move || !IsGamepad(e.Device)) return;
        lock (Sync)
        {
            _seen = true;
            for (int i = 0; i < e.HistorySize; i++)
            {
                long at = e.GetHistoricalEventTime(i);
                Left.OnAxis(Math.Max(e.GetHistoricalAxisValue(Axis.Brake, i), e.GetHistoricalAxisValue(Axis.Ltrigger, i)), at);
                Right.OnAxis(Math.Max(e.GetHistoricalAxisValue(Axis.Gas, i), e.GetHistoricalAxisValue(Axis.Rtrigger, i)), at);
            }
            Left.OnAxis(Math.Max(e.GetAxisValue(Axis.Brake), e.GetAxisValue(Axis.Ltrigger)), e.EventTime);
            Right.OnAxis(Math.Max(e.GetAxisValue(Axis.Gas), e.GetAxisValue(Axis.Rtrigger)), e.EventTime);
        }
    }

    internal static void Reset()
    {
        lock (Sync) { Left.Reset(); Right.Reset(); }
    }

    // The same test MonoGame uses to tell controllers from other devices.
    private static bool IsGamepad(InputDevice? device) => device != null && (device.Sources & InputSourceType.Gamepad) == InputSourceType.Gamepad;

    /// <summary>Replaces the triggers in the state the game is about to use. Everything else stays as MonoGame read it.</summary>
    internal static void Apply(ref GamePadState state)
    {
        bool left, right;
        float leftDepth, rightDepth;
        lock (Sync)
        {
            if (!_seen) return;
            left = Left.Next(); right = Right.Next();
            leftDepth = Left.Depth; rightDepth = Right.Depth;
        }
        // With a second controller there's no telling here whose trigger it was, so MonoGame's own reading stands.
        if (!state.IsConnected || GamePad.GetState(1).IsConnected) return;

        if (VirtualGamePad.IsActive)
        {
            left |= (VirtualGamePad.Buttons & Buttons.LeftTrigger) != 0;
            right |= (VirtualGamePad.Buttons & Buttons.RightTrigger) != 0;
            leftDepth = Math.Max(leftDepth, VirtualGamePad.LeftTrigger);
            rightDepth = Math.Max(rightDepth, VirtualGamePad.RightTrigger);
        }

        Buttons buttons = 0;
        foreach (var button in Others)
            if (state.IsButtonDown(button)) buttons |= button;
        if (left) buttons |= Buttons.LeftTrigger;
        if (right) buttons |= Buttons.RightTrigger;
        state = new GamePadState(state.ThumbSticks, new GamePadTriggers(leftDepth, rightDepth), new GamePadButtons(buttons), state.DPad);
    }

    private static readonly Buttons[] Others =
    {
        Buttons.A, Buttons.B, Buttons.X, Buttons.Y, Buttons.Start, Buttons.Back, Buttons.BigButton,
        Buttons.LeftShoulder, Buttons.RightShoulder, Buttons.LeftStick, Buttons.RightStick
    };
}
