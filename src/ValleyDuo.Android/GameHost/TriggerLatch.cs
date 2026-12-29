using System;

namespace ValleyDuo.GameHost;

/// <summary>
/// One shoulder trigger, so that every press reaches the game exactly once.
/// Android reports presses as they happen, but the game only looks once per tick and compares with the tick before. A
/// press and release between two looks would be gone. Presses are counted here instead, and each is held up for a tick.
/// </summary>
public sealed class TriggerLatch
{
    // Apart, so a trigger resting near the edge can't flicker between pressed and released.
    private const float PressAt = 0.2f, ReleaseAt = 0.12f;
    /// <summary>Presses that may wait for their turn. More would keep switching tools after you've stopped.</summary>
    private const int MaxWaiting = 2;
    /// <summary>Android may deliver a trigger's position after its button's release, though it belongs to that press.</summary>
    private const long SamePressMs = 10;

    private bool _key, _axis, _axisIsOld, _keyUpSincePress, _shown;
    private long _keyUpAt = long.MinValue / 2;
    private int _waiting;
    private float _value;

    private bool Held => _key || (_axis && !_axisIsOld);

    /// <summary>The trigger's button went down or up.</summary>
    public void OnKey(bool down, long timeMs)
    {
        if (down == _key) return;
        // Triggers often report a position and a button for the same press: only the first of the two counts. Pressing
        // again before the trigger came all the way back is a new press, though.
        bool isNew = down && (!Held || _keyUpSincePress);
        _key = down;
        if (down) { if (isNew) Press(); }
        else { _keyUpAt = timeMs; _keyUpSincePress = true; }
    }

    /// <summary>The trigger moved to a position from 0 to 1.</summary>
    public void OnAxis(float value, long timeMs)
    {
        _value = value;
        if (_axis)
        {
            if (value < ReleaseAt) _axis = _axisIsOld = false;
            return;
        }
        if (value <= PressAt) return;
        bool isNew = !Held;
        _axis = true;
        _axisIsOld = isNew && timeMs <= _keyUpAt + SamePressMs;
        if (isNew && !_axisIsOld) Press();
    }

    private void Press()
    {
        _keyUpSincePress = false;
        _waiting = Math.Min(MaxWaiting, _waiting + 1);
    }

    /// <summary>What the game sees for this tick. Call once per tick.</summary>
    public bool Next()
    {
        if (_waiting == 0) return _shown = Held;
        // Still down from the press before: it has to come up for a tick, or the game would see one long press.
        if (_shown) return _shown = false;
        _waiting--;
        return _shown = true;
    }

    /// <summary>How far to say it's pressed. SMAPI and its mods go by this number rather than by the button.</summary>
    public float Depth => _shown ? Math.Max(_value, PressAt + 0.05f) : 0f;

    /// <summary>The game lost the screen, so releases may never arrive.</summary>
    public void Reset()
    {
        _key = _axis = _axisIsOld = _keyUpSincePress = _shown = false;
        _keyUpAt = long.MinValue / 2;
        _waiting = 0;
        _value = 0f;
    }
}
