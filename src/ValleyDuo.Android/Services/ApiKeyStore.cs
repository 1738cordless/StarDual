using System;
using System.IO;
using System.Text.Json;

namespace ValleyDuo.Services;

/// <summary>
/// Keeps the player's Nexus Mods and SteamGridDB keys in app-private storage, encrypted by <see cref="KeystoreCipher"/>.
/// They must never go in config.json: that file is in shared storage, where other apps can read it.
/// </summary>
public static class ApiKeyStore
{
    private sealed class Keys
    {
        public string Nexus { get; set; } = "";
        public string SteamGridDb { get; set; } = "";
    }

    private static readonly object Gate = new();
    private static Keys? _keys;

    public static string Nexus { get { lock (Gate) return Current.Nexus; } }
    public static string SteamGridDb { get { lock (Gate) return Current.SteamGridDb; } }

    /// <summary>
    /// Uses these keys from now on and saves them; null leaves a key as it is. Returns true only once the saved copy has
    /// been read back. On false the keys still work until the app closes.
    /// </summary>
    public static bool Save(string? nexus = null, string? steamGridDb = null)
    {
        lock (Gate)
        {
            _keys = new Keys { Nexus = nexus ?? Current.Nexus, SteamGridDb = steamGridDb ?? Current.SteamGridDb };
            var tmp = AppPaths.ApiKeysFile + ".tmp";
            try
            {
                File.WriteAllBytes(tmp, KeystoreCipher.Encrypt(JsonSerializer.SerializeToUtf8Bytes(_keys)));
                File.Move(tmp, AppPaths.ApiKeysFile, overwrite: true);
                return Read() is { } saved && saved.Nexus == _keys.Nexus && saved.SteamGridDb == _keys.SteamGridDb;
            }
            catch (Exception ex)
            {
                LogFailure("save", ex);
                try { File.Delete(tmp); } catch { }
                return false;
            }
        }
    }

    private static Keys Current => _keys ??= Read() ?? new Keys();

    private static Keys? Read()
    {
        try
        {
            return File.Exists(AppPaths.ApiKeysFile)
                ? JsonSerializer.Deserialize<Keys>(KeystoreCipher.Decrypt(File.ReadAllBytes(AppPaths.ApiKeysFile)))
                : null;
        }
        catch (Exception ex)
        {
            LogFailure("read", ex);
            return null;
        }
    }

    // Only the kind of error, so that no key can end up in a log.
    private static void LogFailure(string action, Exception ex) =>
        Android.Util.Log.Warn("ValleyDuo.Keys", $"Could not {action} the saved keys ({ex.GetType().Name}).");
}
