using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.Loader;
using Android.Content;
using ValleyDuo.Services;

namespace ValleyDuo.GameHost;

/// <summary>
/// Dynamic assembly resolver for the :game process.
/// Safely resolves Desktop Stardew Valley DLLs from /storage/emulated/0/ValleyDuo/desktop/GameFiles/,
/// SMAPI internals from /storage/emulated/0/ValleyDuo/smapi-internal/,
/// and our verified stub assemblies (Steamworks.NET, GalaxyCSharp, TextCopy) from valleyduo-internal/stubs/,
/// while STRICTLY pinning Android/APK assemblies (MonoGame, 0Harmony, SkiaSharp, Newtonsoft.Json, NVorbis, DeepCloner,
/// System.Data.HashFunction.*) and NEVER loading Windows/Desktop BCL DLLs out of GameFiles/.
/// </summary>
public static class AssemblyResolverHost
{
    private static readonly ConcurrentDictionary<string, Assembly?> LoadedByName = new(StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<string> AllowedSmapiSystemAssemblies = new(StringComparer.OrdinalIgnoreCase)
    {
        "System.Net.Http.Formatting"
    };

    // Stardew Valley 1.6.15 compiles against System.Data.HashFunction.xxHash v1.8.2.2 (incompatible with v2.0.0!),
    // so these MUST load from GameFiles/ rather than being blocked as BCL System.* assemblies.
    private static readonly HashSet<string> AllowedGameSystemAssemblies = new(StringComparer.OrdinalIgnoreCase)
    {
        "System.Data.HashFunction.xxHash",
        "System.Data.HashFunction.Interfaces",
        "System.Data.HashFunction.Core"
    };

    private static bool _installed;

    public static void Install(Context context)
    {
        if (_installed) return;
        _installed = true;

        // Signal Cinderbox/SoManyElements/CinderTap runtime environment
        Environment.SetEnvironmentVariable("CINDERBOX", "1");
        Environment.SetEnvironmentVariable("VALLEYDUO", "1");

        // Explicitly pin ALL APK-bundled Android assemblies BEFORE resolving anything from disk!
        // This prevents SMAPI or imported Cinderbox/PC GameFiles from shadowing or double-loading
        // desktop Windows DLLs (e.g. desktop MonoGame, desktop SkiaSharp, duplicate 0Harmony/Newtonsoft.Json).
        PinApkAssembly("MonoGame.Framework", typeof(Microsoft.Xna.Framework.Game).Assembly);
        PinApkAssembly("0Harmony", typeof(HarmonyLib.Harmony).Assembly);
        PinApkAssembly("SkiaSharp", typeof(SkiaSharp.SKBitmap).Assembly);
        PinApkAssembly("Newtonsoft.Json", typeof(Newtonsoft.Json.JsonConvert).Assembly);
        PinApkAssembly("NVorbis", typeof(NVorbis.VorbisReader).Assembly);
        PinApkAssembly("DeepCloner", typeof(Force.DeepCloner.DeepClonerExtensions).Assembly);

        // Pre-index already loaded APK/BCL assemblies
        foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
        {
            var n = asm.GetName().Name;
            if (!string.IsNullOrEmpty(n))
                LoadedByName.TryAdd(n, asm);
        }

        AppDomain.CurrentDomain.AssemblyResolve += (_, args) => Resolve(new AssemblyName(args.Name));
        AssemblyLoadContext.Default.Resolving += (_, asmName) => Resolve(asmName);

        // Wire TextCopy stub directly to Android ClipboardManager
        WireClipboardStub(context);
    }

    private static void PinApkAssembly(string name, Assembly assembly)
    {
        LoadedByName[name] = assembly;
    }

    private static bool IsProtectedSystemOrFrameworkName(string name)
    {
        return name.Equals("mscorlib", StringComparison.OrdinalIgnoreCase)
            || name.Equals("netstandard", StringComparison.OrdinalIgnoreCase)
            || name.Equals("Mono.Android", StringComparison.OrdinalIgnoreCase)
            || name.Equals("Java.Interop", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("System.", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("Microsoft.", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("AndroidX.", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("Xamarin.", StringComparison.OrdinalIgnoreCase);
    }

    public static Assembly? Resolve(AssemblyName asmName)
    {
        var name = asmName.Name;
        if (string.IsNullOrWhiteSpace(name)) return null;

        // 1. Check pinned APK & cached assemblies first
        if (LoadedByName.TryGetValue(name, out var cached) && cached != null)
            return cached;

        // 2. Dynamically check AppDomain in case .NET Android loaded the BCL/APK assembly after Install()
        foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
        {
            if (string.Equals(asm.GetName().Name, name, StringComparison.OrdinalIgnoreCase))
            {
                LoadedByName[name] = asm;
                return asm;
            }
        }

        bool isProtectedSystem = IsProtectedSystemOrFrameworkName(name);

        // 3. Search Stubs -> SMAPI internals -> Desktop GameFiles (strictly guarded!)
        if (!isProtectedSystem)
        {
            var fromStubs = TryLoadFromDir(AppPaths.Stubs, name);
            if (fromStubs != null) return fromStubs;
        }

        if (!isProtectedSystem || AllowedSmapiSystemAssemblies.Contains(name))
        {
            var fromSmapi = TryLoadFromDir(AppPaths.SmapiInternal, name);
            if (fromSmapi != null) return fromSmapi;
        }

        // NEVER load Windows BCL System.*, Microsoft.*, mscorlib, netstandard from Desktop GameFiles —
        // EXCEPT Stardew Valley's own System.Data.HashFunction.* v1.8.2.2 libraries!
        if (!isProtectedSystem || AllowedGameSystemAssemblies.Contains(name))
        {
            var fromGame = TryLoadFromDir(AppPaths.GameFiles, name);
            if (fromGame != null) return fromGame;
        }

        return null;
    }

    private static Assembly? TryLoadFromDir(string dir, string name)
    {
        if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return null;

        var candidate = Path.Combine(dir, name + ".dll");
        if (!File.Exists(candidate)) return null;

        try
        {
            var loaded = AssemblyLoadContext.Default.LoadFromAssemblyPath(candidate);
            LoadedByName[name] = loaded;
            Android.Util.Log.Info("ValleyDuo.Loader", $"Resolved {name} -> {candidate}");
            return loaded;
        }
        catch (Exception ex)
        {
            Android.Util.Log.Warn("ValleyDuo.Loader", $"Failed loading {candidate}: {ex.Message}");
            return null;
        }
    }

    private static void WireClipboardStub(Context context)
    {
        try
        {
            var textCopyAsm = Resolve(new AssemblyName("TextCopy"));
            var svcType = textCopyAsm?.GetType("TextCopy.ClipboardService");
            if (svcType == null) return;

            Func<string?> getter = () =>
            {
                try
                {
                    var cm = context.GetSystemService(Context.ClipboardService) as ClipboardManager;
                    if (cm?.HasPrimaryClip == true && cm.PrimaryClip?.ItemCount > 0)
                        return cm.PrimaryClip.GetItemAt(0)?.CoerceToText(context);
                }
                catch { }
                return null;
            };

            Action<string> setter = text =>
            {
                try
                {
                    var cm = context.GetSystemService(Context.ClipboardService) as ClipboardManager;
                    if (cm != null)
                        cm.PrimaryClip = ClipData.NewPlainText("Stardew Valley", text ?? "");
                }
                catch { }
            };

            svcType.GetProperty("GetTextHandler")?.SetValue(null, getter);
            svcType.GetProperty("SetTextHandler")?.SetValue(null, setter);
        }
        catch (Exception ex)
        {
            Android.Util.Log.Warn("ValleyDuo.Loader", $"Clipboard wire skipped: {ex.Message}");
        }
    }
}
