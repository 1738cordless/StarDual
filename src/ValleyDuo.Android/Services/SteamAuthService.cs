using System;
using System.Threading;
using System.Threading.Tasks;
using SteamKit2;
using SteamKit2.Authentication;

namespace ValleyDuo.Services;

public sealed record SteamAuthResult(string AccountName, string RefreshToken, string GuardData);

/// <summary>
/// Standalone Steam authentication service supporting:
/// 1. Username + Password with Steam Guard Email 2FA, Authenticator TOTP, or One-Tap Steam App Device Confirmation.
/// 2. Passwordless Steam QR / One-Tap Mobile App Login (BeginAuthSessionViaQRAsync).
/// Saves the refresh token into ConfigManager so both Steam Cloud Save Sync and Game File Downloads share one session.
/// </summary>
public static class SteamAuthService
{
    public static bool IsSignedIn =>
        !string.IsNullOrWhiteSpace(ConfigManager.Current.SteamAccountName) &&
        !string.IsNullOrWhiteSpace(ConfigManager.Current.SteamRefreshToken);

    public static string SignedInAccount => ConfigManager.Current.SteamAccountName;

    public static void SignOut()
    {
        ConfigManager.Current.SteamAccountName = "";
        ConfigManager.Current.SteamRefreshToken = "";
        ConfigManager.Current.SteamGuardData = "";
        ConfigManager.Save();
    }

    private sealed class InteractiveAuthenticator : IAuthenticator
    {
        private readonly Func<string, bool, Task<string>> _promptCode;
        private readonly Action<string> _onStatus;

        public InteractiveAuthenticator(Func<string, bool, Task<string>> promptCode, Action<string> onStatus)
        {
            _promptCode = promptCode;
            _onStatus = onStatus;
        }

        public Task<string> GetDeviceCodeAsync(bool previousCodeWasIncorrect)
        {
            _onStatus("Enter your Steam Guard Mobile Authenticator code...");
            return _promptCode("Enter your 5-character Steam Guard Mobile Authenticator code:", previousCodeWasIncorrect);
        }

        public Task<string> GetEmailCodeAsync(string email, bool previousCodeWasIncorrect)
        {
            _onStatus($"Enter the Steam Guard code emailed to {email}...");
            return _promptCode($"Enter the Steam Guard verification code sent to {email}:", previousCodeWasIncorrect);
        }

        public Task<bool> AcceptDeviceConfirmationAsync()
        {
            _onStatus("Open the Steam Mobile app and tap Approve to confirm sign-in...");
            return Task.FromResult(true);
        }
    }

    public static async Task<SteamAuthResult> SignInWithCredentialsAsync(
        string username,
        string password,
        Func<string, bool, Task<string>> prompt2FaCode,
        Action<string> onStatus,
        CancellationToken ct = default)
    {
        var cfg = SteamConfiguration.Create(b => b.WithProtocolTypes(ProtocolTypes.WebSocket));
        var client = new SteamClient(cfg);
        var callbacks = new CallbackManager(client);

        var connectedTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        callbacks.Subscribe<SteamClient.ConnectedCallback>(_ => connectedTcs.TrySetResult(true));
        callbacks.Subscribe<SteamClient.DisconnectedCallback>(cb =>
        {
            if (!connectedTcs.Task.IsCompleted)
                connectedTcs.TrySetException(new Exception("Could not connect to Steam servers. Check your internet connection."));
            else if (!cb.UserInitiated)
            {
                // Reconnect automatically if the user switched to the Steam Mobile app to approve login!
                try { client.Connect(); } catch { }
            }
        });

        using var pumpCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var pumpTask = Task.Run(() =>
        {
            while (!pumpCts.Token.IsCancellationRequested)
                callbacks.RunWaitCallbacks(TimeSpan.FromMilliseconds(100));
        }, pumpCts.Token);

        try
        {
            onStatus("Connecting to Steam...");
            client.Connect();
            await connectedTcs.Task.WaitAsync(TimeSpan.FromSeconds(20), ct);

            onStatus("Verifying Steam credentials...");
            string existingGuard = ConfigManager.Current.SteamGuardData;
            var session = await client.Authentication.BeginAuthSessionViaCredentialsAsync(new AuthSessionDetails
            {
                Username = username.Trim(),
                Password = password,
                IsPersistentSession = true,
                DeviceFriendlyName = "Valley Duo (Android)",
                GuardData = string.IsNullOrWhiteSpace(existingGuard) ? null : existingGuard,
                Authenticator = new InteractiveAuthenticator(prompt2FaCode, onStatus)
            });

            var result = await session.PollingWaitForResultAsync(ct);
            var guard = !string.IsNullOrWhiteSpace(result.NewGuardData) ? result.NewGuardData : existingGuard;
            SaveSession(result.AccountName, result.RefreshToken, guard);
            onStatus($"Signed in as {result.AccountName}!");
            return new SteamAuthResult(result.AccountName, result.RefreshToken, guard);
        }
        finally
        {
            pumpCts.Cancel();
            try { client.Disconnect(); } catch { }
            try { await pumpTask; } catch { }
        }
    }

    /// <summary>
    /// Passwordless QR / One-Tap Steam Mobile App login.
    /// Passes the live s.team/q/... challenge URL to onChallengeUrl so the UI can show
    /// a "Open in Steam App" button or scannable QR code.
    /// </summary>
    public static async Task<SteamAuthResult> SignInWithQrAsync(
        Action<string> onChallengeUrl,
        Action<string> onStatus,
        CancellationToken ct = default)
    {
        var cfg = SteamConfiguration.Create(b => b.WithProtocolTypes(ProtocolTypes.WebSocket));
        var client = new SteamClient(cfg);
        var callbacks = new CallbackManager(client);

        var connectedTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        callbacks.Subscribe<SteamClient.ConnectedCallback>(_ => connectedTcs.TrySetResult(true));
        callbacks.Subscribe<SteamClient.DisconnectedCallback>(cb =>
        {
            if (!connectedTcs.Task.IsCompleted)
                connectedTcs.TrySetException(new Exception("Could not connect to Steam servers."));
            else if (!cb.UserInitiated)
            {
                try { client.Connect(); } catch { }
            }
        });

        using var pumpCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var pumpTask = Task.Run(() =>
        {
            while (!pumpCts.Token.IsCancellationRequested)
                callbacks.RunWaitCallbacks(TimeSpan.FromMilliseconds(100));
        }, pumpCts.Token);

        try
        {
            onStatus("Connecting to Steam for QR / Mobile App sign-in...");
            client.Connect();
            await connectedTcs.Task.WaitAsync(TimeSpan.FromSeconds(20), ct);

            var session = await client.Authentication.BeginAuthSessionViaQRAsync(new AuthSessionDetails
            {
                IsPersistentSession = true,
                DeviceFriendlyName = "Valley Duo (Android)"
            });

            session.ChallengeURLChanged = () =>
            {
                if (!string.IsNullOrWhiteSpace(session.ChallengeURL))
                    onChallengeUrl(session.ChallengeURL);
            };

            onChallengeUrl(session.ChallengeURL);
            onStatus("Approve in the Steam Mobile app (or scan with another device)...");

            var result = await session.PollingWaitForResultAsync(ct);
            SaveSession(result.AccountName, result.RefreshToken, result.NewGuardData ?? "");
            onStatus($"Signed in as {result.AccountName}!");
            return new SteamAuthResult(result.AccountName, result.RefreshToken, result.NewGuardData ?? "");
        }
        finally
        {
            pumpCts.Cancel();
            try { client.Disconnect(); } catch { }
            try { await pumpTask; } catch { }
        }
    }

    private static void SaveSession(string accountName, string refreshToken, string guardData)
    {
        ConfigManager.Current.SteamAccountName = accountName;
        ConfigManager.Current.SteamRefreshToken = refreshToken;
        if (!string.IsNullOrWhiteSpace(guardData))
            ConfigManager.Current.SteamGuardData = guardData;
        ConfigManager.Save();
    }
}
