using System;
using System.Collections.Concurrent;
using System.IO;
using System.Reflection;
using System.Runtime.Loader;
using Android.Content;
using ValleyDuo.Services;

namespace ValleyDuo.GameHost;

/// <summary>
/// Dynamic assembly resolver for the :game process.
/// Loads Desktop Stardew Valley DLLs from /storage/emulated/0/ValleyDuo/desktop/GameFiles/,
/// SMAPI internals from /storage/emulated/0/ValleyDuo/smapi-internal/,
/// and our verified stub assemblies (Steamworks.NET, GalaxyCSharp, TextCopy) from valleyduo-internal/stubs/.
/// </summary>
public static class AssemblyResolverHost
{
    private static readonly ConcurrentDictionary<string, Assembly?> LoadedByName = new(StringComparer.OrdinalIgnoreCase);
    private static bool _installed;

    public static void Install(Context context)
    {
        if (_installed) return;
        _installed = true;

        // Signal Cinderbox/SoManyElements/CinderTap runtime environment
        Environment.SetEnvironmentVariable("CINDERBOX", "1");
        Environment.SetEnvironmentVariable("VALLEYDUO", "1");

        // Pre-index already loaded APK assemblies (MonoGame.Framework, SkiaSharp, 0Harmony, etc.)
        foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
        {
            var n = asm.GetName().Name;
            if (!string.IsNullOrEmpty(n))
                LoadedByName[n] = asm;
        }

        AppDomain.CurrentDomain.AssemblyResolve += (_, args) => Resolve(new AssemblyName(args.Name));
        AssemblyLoadContext.Default.Resolving += (_, asmName) => Resolve(asmName);

        // Wire TextCopy stub directly to Android ClipboardManager
        WireClipboardStub(context);
    }

    public static Assembly? Resolve(AssemblyName asmName)
    {
        var name = asmName.Name;
        if (string.IsNullOrWhiteSpace(name)) return null;

        // Always keep our patched Android MonoGame.Framework from the APK — NEVER load desktop MonoGame from GameFiles!
        if (name.Equals("MonoGame.Framework", StringComparison.OrdinalIgnoreCase))
            return typeof(Microsoft.Xna.Framework.Game).Assembly;

        if (LoadedByName.TryGetValue(name, out var cached) && cached != null)
            return cached;

        // Search order: Stubs -> SMAPI internals -> Desktop GameFiles
        string[] searchDirs =
        {
            AppPaths.Stubs,
            AppPaths.SmapiInternal,
            AppPaths.GameFiles
        };

        foreach (var dir in searchDirs)
        {
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) continue;

            var candidate = Path.Combine(dir, name + ".dll");
            if (File.Exists(candidate))
            {
                try
                {
                    var loaded = AssemblyLoadContext.Default.LoadFromAssemblyPath(candidate);
                    LoadedByName[name] = loaded;
                    return loaded;
                }
                catch (Exception ex)
                {
                    Android.Util.Log.Warn("ValleyDuo.Loader", $"Failed loading {candidate}: {ex.Message}");
                }
            }
        }

        return null;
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
