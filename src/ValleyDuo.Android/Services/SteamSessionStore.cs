using System;
using System.IO;
using System.Text.Json;

namespace ValleyDuo.Services;

/// <summary>A saved Steam sign-in. Deliberately not a record, so ToString() can never print the token.</summary>
public sealed class SteamSession
{
    public string AccountName { get; set; } = "";
    public string RefreshToken { get; set; } = "";
    public string GuardData { get; set; } = "";
}

/// <summary>
/// Keeps the Steam sign-in in app-private storage, encrypted by <see cref="KeystoreCipher"/>.
/// It must never go in config.json: that file is in shared storage, where other apps can read it.
/// Failures are logged by exception type only, so nothing secret can reach a log.
/// </summary>
public static class SteamSessionStore
{
    private static readonly object Gate = new();
    private static SteamSession? _current;
    private static bool _loaded;

    /// <summary>The saved sign-in, or null when signed out.</summary>
    public static SteamSession? Current
    {
        get
        {
            lock (Gate)
            {
                if (!_loaded)
                {
                    _current = ReadFile();
                    _loaded = true;
                }
                return _current;
            }
        }
    }

    /// <summary>
    /// Uses this sign-in from now on and saves it. Returns true only once the saved copy has been read
    /// back successfully. On false the sign-in still works until the app closes.
    /// </summary>
    public static bool Save(SteamSession session)
    {
        lock (Gate)
        {
            _current = session;
            _loaded = true;

            var path = AppPaths.SteamSessionFile;
            var tmp = path + ".tmp";
            try
            {
                File.WriteAllBytes(tmp, KeystoreCipher.Encrypt(JsonSerializer.SerializeToUtf8Bytes(session)));
                File.Move(tmp, path, overwrite: true);
                var saved = ReadFile();
                if (saved != null &&
                    saved.AccountName == session.AccountName &&
                    saved.RefreshToken == session.RefreshToken &&
                    saved.GuardData == session.GuardData)
                    return true;
            }
            catch (Exception ex)
            {
                LogFailure("save", ex);
            }

            // Don't leave an older account's sign-in behind to reappear on the next launch.
            DeleteFile(tmp);
            DeleteFile(path);
            return false;
        }
    }

    public static void Clear()
    {
        lock (Gate)
        {
            _current = null;
            _loaded = true;
            DeleteFile(AppPaths.SteamSessionFile);
        }
    }

    private static SteamSession? ReadFile()
    {
        try
        {
            var path = AppPaths.SteamSessionFile;
            if (!File.Exists(path)) return null;
            var session = JsonSerializer.Deserialize<SteamSession>(KeystoreCipher.Decrypt(File.ReadAllBytes(path)));
            return string.IsNullOrWhiteSpace(session?.AccountName) || string.IsNullOrWhiteSpace(session.RefreshToken)
                ? null
                : session;
        }
        catch (Exception ex)
        {
            LogFailure("read", ex);
            return null;
        }
    }

    private static void DeleteFile(string path)
    {
        try { File.Delete(path); }
        catch (Exception ex) { LogFailure("delete", ex); }
    }

    private static void LogFailure(string action, Exception ex) =>
        Android.Util.Log.Warn("ValleyDuo.Steam", $"Could not {action} the saved Steam sign-in ({ex.GetType().Name}).");
}
