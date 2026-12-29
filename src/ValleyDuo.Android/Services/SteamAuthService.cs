using System;
using System.Threading;
using System.Threading.Tasks;
using Android.Graphics;
using QRCoder;
using SteamKit2.Authentication;

namespace ValleyDuo.Services;

public sealed record SteamAuthResult(string AccountName, string RefreshToken, string GuardData);

/// <summary>
/// Standalone Steam authentication service powered by ResilientSteamSession (live CM discovery + WebSocket/TCP fallback).
/// Supports BOTH Passwordless QR / Steam Mobile App Sign-In (with real scannable QR Bitmap rendering!)
/// AND Username + Password (Email 2FA, Authenticator TOTP, Mobile App Approval).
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

    /// <summary>Renders a crisp, high-contrast scannable QR code Bitmap for the Steam s.team/q/... URL.</summary>
    public static Bitmap? RenderQrBitmap(string url, int pixelSize = 512)
    {
        try
        {
            using var gen = new QRCodeGenerator();
            using var data = gen.CreateQrCode(url, QRCodeGenerator.ECCLevel.M);
            var matrix = data.ModuleMatrix;
            int modules = matrix.Count;
            int quiet = 2;
            int total = modules + quiet * 2;
            int scale = Math.Max(4, pixelSize / total);
            int size = total * scale;

            var bmp = Bitmap.CreateBitmap(size, size, Bitmap.Config.Argb8888!)!;
            using var canvas = new Canvas(bmp);
            canvas.DrawColor(Color.White);
            using var darkPaint = new Paint { Color = Color.Black };
            darkPaint.SetStyle(Paint.Style.Fill);

            for (int y = 0; y < modules; y++)
            {
                for (int x = 0; x < modules; x++)
                {
                    if (matrix[y][x])
                    {
                        float left = (x + quiet) * scale;
                        float top = (y + quiet) * scale;
                        canvas.DrawRect(left, top, left + scale, top + scale, darkPaint);
                    }
                }
            }
            return bmp;
        }
        catch { return null; }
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
        using var conn = await ResilientSteamSession.ConnectAsync(onStatus, ct);

        onStatus("Verifying Steam credentials...");
        string existingGuard = ConfigManager.Current.SteamGuardData;
        var session = await conn.Client.Authentication.BeginAuthSessionViaCredentialsAsync(new AuthSessionDetails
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

    public static async Task<SteamAuthResult> SignInWithQrAsync(
        Action<string> onChallengeUrl,
        Action<string> onStatus,
        CancellationToken ct = default)
    {
        using var conn = await ResilientSteamSession.ConnectAsync(onStatus, ct);

        onStatus("Requesting Steam QR session...");
        var session = await conn.Client.Authentication.BeginAuthSessionViaQRAsync(new AuthSessionDetails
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
        onStatus("Scan the QR code with the Steam Mobile app, or tap Open in Steam App.");

        var result = await session.PollingWaitForResultAsync(ct);
        SaveSession(result.AccountName, result.RefreshToken, result.NewGuardData ?? "");
        onStatus($"Signed in as {result.AccountName}!");
        return new SteamAuthResult(result.AccountName, result.RefreshToken, result.NewGuardData ?? "");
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
