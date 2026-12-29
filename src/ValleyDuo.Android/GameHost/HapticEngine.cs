using System;
using System.Collections.Generic;

namespace ValleyDuo.GameHost;

/// <summary>One vibration: pulses of (milliseconds, strength 0-1), where strength 0 is a pause.</summary>
internal sealed class HapticEffect
{
    internal readonly (int Ms, float Power)[] Pulses;
    internal readonly int Length;
    internal readonly float Peak;

    internal HapticEffect(params (int Ms, float Power)[] pulses)
    {
        Pulses = pulses;
        foreach (var (ms, power) in pulses) { Length += ms; Peak = MathF.Max(Peak, power); }
    }
}

/// <summary>What the motor should do. Kept apart from Android so the timing rules can be tested on their own.</summary>
internal interface IHapticOutput
{
    void Play(HapticEffect effect);
    void Hold(float power, int ms);
    void Stop();
}

/// <summary>
/// Decides what is felt when several things happen at once. There is one motor, and starting a vibration cuts off the
/// one before it, so without rules a menu tick would cut an explosion short.
///
/// Two sources feed it: short effects that go with a sound (<see cref="Play"/>), and the game's own controller rumble,
/// which arrives as a strength on every tick (<see cref="Rumble"/>).
/// </summary>
internal sealed class HapticEngine
{
    /// <summary>Rumble is sent in stretches this long and renewed, so it can never get stuck on if the game freezes.</summary>
    private const int HoldMs = 400;
    private const int RenewMs = 60;
    /// <summary>Weaker or equal effects closer together than this would blur into a buzz.</summary>
    private const int MinGapMs = 45;

    private readonly IHapticOutput _output;
    private readonly Func<long> _clock;
    private readonly object _sync = new();

    private long _effectStart = -10_000, _effectEnd = -10_000, _holdEnd;
    private float _effectPeak, _level;
    private bool _covered;

    internal HapticEngine(IHapticOutput output, Func<long> clock) { _output = output; _clock = clock; }

    internal void Play(HapticEffect effect)
    {
        lock (_sync)
        {
            long now = _clock();
            bool recent = now < _effectEnd || now - _effectStart < MinGapMs;
            if (recent && effect.Peak <= _effectPeak) return;
            if (_level > effect.Peak) return;
            _effectStart = now;
            _effectEnd = now + effect.Length;
            _effectPeak = effect.Peak;
            // The game also rumbles when a tool lands. The effect says the same thing more crisply, so the rest of that
            // rumble would only smear it.
            _covered = true;
            _level = 0f;
            _output.Play(effect);
        }
    }

    /// <summary>The game's rumble strength this tick, 0 when there is none.</summary>
    internal void Rumble(float power)
    {
        lock (_sync)
        {
            if (power <= 0f)
            {
                _covered = false;
                if (_level <= 0f) return;
                _level = 0f;
                _output.Stop();
                return;
            }

            long now = _clock();
            if (now < _effectEnd || _covered)
            {
                if (power <= _effectPeak) { _covered = true; return; }
                _covered = false;
                _effectEnd = now;
            }
            if (_level > 0f && MathF.Abs(power - _level) < 0.05f && now < _holdEnd - RenewMs) return;
            _level = power;
            _holdEnd = now + HoldMs;
            _output.Hold(power, HoldMs);
        }
    }

    internal void Stop()
    {
        lock (_sync)
        {
            _level = 0f;
            _covered = false;
            _effectEnd = _clock();
            _output.Stop();
        }
    }
}

/// <summary>
/// Which sounds can be felt. Everything the player does in Stardew makes a sound at the exact moment it lands, so
/// following the sounds keeps vibration in step with the game, also for mods that reuse them. Footsteps, music,
/// animals and typing dialogue are left out on purpose: they'd never stop buzzing.
/// </summary>
internal static class HapticCues
{
    // Interface
    private static readonly HapticEffect Tick = new((12, 0.28f));
    private static readonly HapticEffect Click = new((16, 0.42f));
    private static readonly HapticEffect Confirm = new((20, 0.55f));
    private static readonly HapticEffect Refuse = new((18, 0.50f), (45, 0f), (18, 0.50f));
    private static readonly HapticEffect Paid = new((14, 0.40f), (40, 0f), (22, 0.60f));

    // Small things in the world
    private static readonly HapticEffect Soft = new((18, 0.32f));
    private static readonly HapticEffect Pluck = new((14, 0.60f), (30, 0f), (12, 0.35f));
    private static readonly HapticEffect Door = new((22, 0.50f));
    private static readonly HapticEffect Water = new((30, 0.30f), (20, 0.20f));
    private static readonly HapticEffect Swing = new((22, 0.30f));

    // Hits
    private static readonly HapticEffect Dig = new((28, 0.60f));
    private static readonly HapticEffect Chop = new((34, 0.95f), (28, 0.50f), (24, 0.22f));
    private static readonly HapticEffect Strike = new((24, 0.85f), (14, 0.25f));
    private static readonly HapticEffect Hit = new((28, 0.70f));
    private static readonly HapticEffect Crit = new((26, 0.95f), (30, 0f), (22, 0.60f));
    private static readonly HapticEffect Break = new((30, 0.90f), (25, 0.45f), (25, 0.20f));
    private static readonly HapticEffect Hurt = new((60, 1f), (50, 0.50f), (40, 0.25f));
    // Comes in the same tick as the last chop, so it has to be stronger than one or it is never felt.
    private static readonly HapticEffect Crack = new((38, 1f), (30, 0.45f), (45, 0f), (45, 0.70f), (40, 0.30f));
    private static readonly HapticEffect Fall = new((70, 1f), (60, 0.60f), (70, 0.35f), (70, 0.15f));

    // Fishing
    private static readonly HapticEffect Cast = new((20, 0.35f), (30, 0.55f));
    private static readonly HapticEffect Bite = new((55, 1f), (60, 0f), (75, 1f));
    private static readonly HapticEffect Hooked = new((60, 1f), (40, 0.50f));

    // Moments
    private static readonly HapticEffect Charge = new((35, 0.50f));
    private static readonly HapticEffect Reward = new((20, 0.45f), (70, 0f), (20, 0.60f), (70, 0f), (45, 0.80f));
    private static readonly HapticEffect Thunder = new((60, 0.60f), (90, 0.40f), (120, 0.20f));

    /// <summary>How near the player something must be to be felt, in tiles.</summary>
    private const float Near = 3f, Around = 9f;

    private static readonly Dictionary<string, (HapticEffect Effect, float Range)> Map = Build();

    internal static HapticEffect Preview => Chop;

    internal static bool TryGet(string cue, out HapticEffect effect, out float range)
    {
        // The bite sound can be changed in the game's options: fishBite, fishBite_alternate_0 and so on.
        if (cue.StartsWith("fishBite", StringComparison.Ordinal)) { effect = Bite; range = Near; return true; }
        bool found = Map.TryGetValue(cue, out var entry);
        effect = entry.Effect;
        range = entry.Range;
        return found;
    }

    private static Dictionary<string, (HapticEffect, float)> Build()
    {
        var map = new Dictionary<string, (HapticEffect, float)>(StringComparer.Ordinal);
        void Add(HapticEffect effect, float range, params string[] cues) { foreach (var c in cues) map[c] = (effect, range); }

        Add(Tick, Near, "shiny4", "shwip", "toolSwap", "smallSelect", "Cowboy_gunshot");
        Add(Click, Near, "drumkit6", "dwop", "coin", "button1", "pickUpItem", "bigDeSelect", "purchaseRepeat", "Ship");
        Add(Confirm, Near, "bigSelect", "select", "throwDownITem", "backpackIN", "crafting");
        Add(Refuse, Near, "cancel");
        Add(Paid, Near, "purchase", "purchaseClick", "sell", "qi_shop_purchase");

        Add(Soft, Near, "leafrustle", "cut", "weed_cut", "moss_cut", "eat", "gulp", "scissors", "Milking", "dirtyHit");
        Add(Pluck, Near, "harvest");
        Add(Door, Near, "doorOpen", "doorClose", "doorCreak", "doorCreakReverse", "openChest", "openBox", "trashcan", "trashcanlid", "stairsdown");
        Add(Water, Near, "wateringCan", "slosh", "dropItemInWater", "pullItemFromWater");
        Add(Swing, Near, "swordswipe", "daggerswipe", "clubswipe", "slingshot");

        Add(Dig, Near, "hoeHit", "woodyHit");
        Add(Chop, Near, "axchop", "axe", "woodWhack");
        Add(Strike, Near, "hammer", "parry");
        Add(Hit, Near, "hitEnemy", "slimeHit", "shadowHit", "skeletonHit", "serpentHit", "rockGolemHit", "clubhit");
        Add(Crit, Near, "crit");
        Add(Break, Near, "stoneCrack", "boulderCrack", "breakingGlass", "potterySmash");
        Add(Break, Around, "boulderBreak", "clubSmash");
        Add(Hurt, Near, "ow");
        Add(Crack, Around, "treecrack", "stumpCrack");
        Add(Fall, Around, "treethud");

        Add(Cast, Near, "cast");
        Add(Hooked, Near, "FishHit");
        Add(Hit, Near, "fishSlap");

        Add(Charge, Near, "toolCharge");
        Add(Reward, Near, "newRecipe", "reward", "questcomplete", "achievement", "getNewSpecialItem", "stardrop", "newRecord");
        Add(Thunder, Around, "thunder");
        return map;
    }
}
