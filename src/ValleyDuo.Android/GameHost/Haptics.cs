using System;
using System.Collections.Concurrent;
using System.IO;
using System.Reflection;
using System.Threading;
using Android.Content;
using Android.OS;
using Android.Views;
using HarmonyLib;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using ValleyDuo.Services;
using Thread = System.Threading.Thread;

namespace ValleyDuo.GameHost;

/// <summary>
/// Vibration while playing. Stardew has some of its own, but MonoGame sends it to the controller's motor, and the
/// built-in controls of a handheld don't have one: the motor belongs to the device. So nothing was ever felt.
///
/// This sends the game's rumble to the device's motor (or to a connected controller that has its own) and adds short
/// effects for what the player does, see <see cref="HapticCues"/>. The rules for overlaps are in <see cref="HapticEngine"/>.
/// </summary>
internal static class Haptics
{
    private static HapticEngine? _engine;
    private static FieldInfo? _optionsField, _rumbleField, _eventUpField;
    private static PropertyInfo? _optionsProp, _playerProp, _tileProp;
    private static Func<bool>? _isFestival;

    /// <summary>Call before the game starts.</summary>
    internal static void Install(Harmony harmony, Assembly game)
    {
        if (!ConfigManager.Current.HapticFeedback) return;
        try
        {
            const BindingFlags Statics = BindingFlags.Public | BindingFlags.Static;
            var game1 = game.GetType("StardewValley.Game1");
            _optionsProp = game1?.GetProperty("options", Statics);
            _optionsField = game1?.GetField("options", Statics);
            _rumbleField = game.GetType("StardewValley.Options")?.GetField("rumble", BindingFlags.Public | BindingFlags.Instance);
            _playerProp = game1?.GetProperty("player", Statics);
            _tileProp = game.GetType("StardewValley.Character")?.GetProperty("Tile", BindingFlags.Public | BindingFlags.Instance);
            _eventUpField = game1?.GetField("eventUp", Statics);
            if (game1?.GetMethod("isFestival", Statics, null, Type.EmptyTypes, null) is MethodInfo festival)
                _isFestival = (Func<bool>)Delegate.CreateDelegate(typeof(Func<bool>), festival);

            _engine = new HapticEngine(new DeviceMotor(ConfigManager.Current.HapticStrength), () => System.Environment.TickCount64);

            // Apart, so that if one can't be patched the other still works.
            Patch(harmony, "rumble",
                typeof(GamePad).GetMethod(nameof(GamePad.SetVibration), new[] { typeof(int), typeof(float), typeof(float), typeof(float), typeof(float) }),
                prefix: nameof(Prefix_SetVibration));
            Patch(harmony, "sounds",
                game.GetType("StardewValley.Audio.SoundsHelper")?.GetMethod("PlayLocal", BindingFlags.Public | BindingFlags.Instance),
                postfix: nameof(Postfix_PlayLocal));
        }
        catch (Exception ex) { Android.Util.Log.Error("ValleyDuo.Haptics", $"Vibration is off: {ex}"); }
    }

    private static void Patch(Harmony harmony, string what, MethodInfo? target, string? prefix = null, string? postfix = null)
    {
        try
        {
            if (target == null) throw new MissingMethodException($"no method to patch for {what}");
            harmony.Patch(target,
                prefix: prefix == null ? null : new HarmonyMethod(typeof(Haptics), prefix),
                postfix: postfix == null ? null : new HarmonyMethod(typeof(Haptics), postfix));
        }
        catch (Exception ex) { Android.Util.Log.Error("ValleyDuo.Haptics", $"No vibration from {what}: {ex}"); }
    }

    /// <summary>For when the game goes to the background.</summary>
    internal static void Stop() => _engine?.Stop();

    private static DeviceMotor? _previewMotor;
    private static HapticEngine? _preview;

    /// <summary>One chop at the given strength, for the slider in the launcher's settings.</summary>
    internal static void Preview(float strength)
    {
        _previewMotor ??= new DeviceMotor(strength);
        _previewMotor.Strength = strength;
        _preview ??= new HapticEngine(_previewMotor, () => System.Environment.TickCount64);
        _preview.Play(HapticCues.Preview);
    }

    private static bool Prefix_SetVibration(int index, float leftMotor, float rightMotor, float leftTrigger, float rightTrigger, ref bool __result)
    {
        if (_engine == null || index != 0) return true; // other players' controllers are MonoGame's business
        float power = MathF.Max(MathF.Max(leftMotor, rightMotor), MathF.Max(leftTrigger, rightTrigger));
        _engine.Rumble(power <= 0f ? 0f : FromGame(power));
        __result = true;
        return false;
    }

    /// <summary>The game's numbers are for big controller motors, where 0.1 is noticeable. A handheld's needs a head start.</summary>
    private static float FromGame(float power) => 0.18f + 0.82f * MathF.Pow(MathF.Min(1f, power), 0.8f);

    private static void Postfix_PlayLocal(string cueName, Vector2? position, object context, bool __result)
    {
        // __result is false for sounds that weren't played, such as one on the far side of the map.
        if (!__result || cueName == null || _engine == null) return;
        try
        {
            if (!HapticCues.TryGet(cueName, out var effect, out float range)) return;
            if (Convert.ToInt32(context) != 0) return; // made by a villager or animal
            if (_rumbleField?.GetValue(_optionsProp?.GetValue(null) ?? _optionsField?.GetValue(null)) is false) return;
            if (position is Vector2 at)
            {
                // Someone else's cutscene, axe or door.
                if (_eventUpField?.GetValue(null) is true && _isFestival?.Invoke() != true) return;
                if (_playerProp?.GetValue(null) is object player && _tileProp?.GetValue(player) is Vector2 tile
                    && Vector2.DistanceSquared(tile, at) > range * range) return;
            }
            _engine.Play(effect);
        }
        catch (Exception ex) { HostLog.Once("Haptics", ex); }
    }

    /// <summary>Talks to Android from its own thread, because that is a call to another process and the game can't wait for it.</summary>
    private sealed class DeviceMotor : IHapticOutput
    {
        private readonly BlockingCollection<Action> _jobs = new();
        private Vibrator? _vibrator;
        private bool _canVary, _logged;
        private long _lookAgainAt;

        internal volatile float Strength;

        internal DeviceMotor(float strength)
        {
            Strength = strength;
            new Thread(Run) { IsBackground = true, Name = "ValleyDuo haptics" }.Start();
        }

        public void Play(HapticEffect effect) => _jobs.Add(() =>
        {
            var timings = new long[effect.Pulses.Length + 1];
            var levels = new int[timings.Length]; // starts with a pause of 0 ms, which motors without levels expect
            for (int i = 0; i < effect.Pulses.Length; i++)
            {
                var (ms, power) = effect.Pulses[i];
                timings[i + 1] = ms;
                levels[i + 1] = Level(power);
            }
            Vibrate(_canVary ? VibrationEffect.CreateWaveform(timings, levels, -1) : VibrationEffect.CreateWaveform(OnOff(effect), -1));
        });

        public void Hold(float power, int ms) => _jobs.Add(() =>
        {
            if (_canVary) { Vibrate(VibrationEffect.CreateOneShot(ms, Level(power))); return; }
            // Full strength is all this motor has, so a weak rumble becomes short taps.
            float weighted = power * Strength;
            if (weighted >= 0.6f) { Vibrate(VibrationEffect.CreateOneShot(ms, VibrationEffect.DefaultAmplitude)); return; }
            int pause = weighted < 0.35f ? 60 : 30;
            var taps = new long[ms / (12 + pause) * 2];
            for (int i = 0; i < taps.Length; i++) taps[i] = i == 0 ? 0 : i % 2 == 1 ? 12 : pause;
            Vibrate(VibrationEffect.CreateWaveform(taps, -1));
        });

        public void Stop() => _jobs.Add(() => _vibrator?.Cancel());

        private int Level(float power) => power <= 0f ? 0 : (int)Math.Clamp(power * Strength * 255f, 1f, 255f);

        /// <summary>For motors that are only on or off: weaker pulses become shorter, and the faint tails go.</summary>
        private long[] OnOff(HapticEffect effect)
        {
            var timings = new System.Collections.Generic.List<long> { 0 };
            bool on = false;
            foreach (var (ms, power) in effect.Pulses)
            {
                bool felt = power >= 0.28f;
                long length = felt ? (long)Math.Max(10f, ms * Math.Clamp((0.4f + 0.6f * power) * Strength, 0.3f, 1.5f)) : ms;
                if (felt == on) timings[^1] += length;
                else { timings.Add(length); on = felt; }
            }
            return timings.ToArray();
        }

        private void Run()
        {
            foreach (var job in _jobs.GetConsumingEnumerable())
            {
                try { FindMotor(); job(); }
                catch (Exception ex) { HostLog.Once("Haptics", ex); }
            }
        }

        private void Vibrate(VibrationEffect? effect)
        {
            if (_vibrator == null || effect == null) return;
            // Say it belongs to a game. Unlabelled vibration can be muted along with keyboard and touch feedback.
            if (Build.VERSION.SdkInt >= BuildVersionCodes.Tiramisu)
                _vibrator.Vibrate(effect, VibrationAttributes.CreateForUsage((int)VibrationAttributesUsageClass.Media));
            else
            {
                using var builder = new Android.Media.AudioAttributes.Builder();
                _vibrator.Vibrate(effect, builder.SetUsage(Android.Media.AudioUsageKind.Game)!.Build());
            }
        }

        private void FindMotor()
        {
            long now = System.Environment.TickCount64;
            if (now < _lookAgainAt) return;
            _lookAgainAt = now + 3000; // a controller may be connected or taken away while playing
            _vibrator = ControllerMotor() ?? SystemMotor();
            _canVary = _vibrator?.HasAmplitudeControl == true;
            if (_logged) return;
            _logged = true;
            string line = $"{DateTime.Now:O} {Build.Manufacturer} {Build.Model}, Android {(int)Build.VERSION.SdkInt}: " +
                $"device motor {SystemMotor() != null}, controller motor {ControllerMotor() != null}, variable strength {_canVary}, setting {Strength:0.00}";
            Android.Util.Log.Info("ValleyDuo.Haptics", line);
            try { File.WriteAllText(Path.Combine(AppPaths.Logs, "haptics-info.txt"), line); } catch { }
        }

        private static Vibrator? SystemMotor()
        {
            var context = Android.App.Application.Context;
            var vibrator = Build.VERSION.SdkInt >= BuildVersionCodes.S
                ? (context.GetSystemService(Context.VibratorManagerService) as VibratorManager)?.DefaultVibrator
                : context.GetSystemService(Context.VibratorService) as Vibrator;
            return vibrator?.HasVibrator == true ? vibrator : null;
        }

        private static Vibrator? ControllerMotor()
        {
            foreach (int id in InputDevice.GetDeviceIds() ?? Array.Empty<int>())
            {
                var device = InputDevice.GetDevice(id);
                if (device == null || device.IsVirtual || (device.Sources & InputSourceType.Gamepad) != InputSourceType.Gamepad) continue;
                // Built-in controls can claim a motor that does nothing, so only believe controllers that are plugged in.
                if (Build.VERSION.SdkInt >= BuildVersionCodes.Q && !device.IsExternal) continue;
                var vibrator = Build.VERSION.SdkInt >= BuildVersionCodes.S ? device.VibratorManager?.DefaultVibrator : device.Vibrator;
                if (vibrator?.HasVibrator == true) return vibrator;
            }
            return null;
        }
    }
}
