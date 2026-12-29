using System;
using System.Threading;
using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Net.Wifi;
using Android.OS;

namespace ValleyDuo.Services;

/// <summary>
/// Foreground dataSync service + Partial WakeLock + High-Perf Wi-Fi Lock.
/// Keeps Valley Duo alive when "Keep App Running" is toggled on, during Steam/update downloads,
/// and while Dual-OLED Screen-Off mode is active so Android 16 never kills or sleeps the process!
/// </summary>
[Service(
    Name = "com.cordless.valleyduo.KeepAliveService",
    Exported = false,
    ForegroundServiceType = ForegroundService.TypeDataSync)]
public sealed class KeepAliveService : Service
{
    private const string ChannelId = "valleyduo_keepalive";
    private const int NotificationId = 41315;
    public const string ExtraStatus = "status_text";

    private PowerManager.WakeLock? _wakeLock;
    private WifiManager.WifiLock? _wifiLock;

    public static bool IsRunning { get; private set; }
    private static int _activeDownloadRefs;
    private static volatile bool _appClosed;
    private static volatile KeepAliveService? _instance;
    private volatile int _lastStartId;

    /// <summary>The launcher is on screen again, so "Keep App Running" counts again.</summary>
    public static void AppOpened() => _appClosed = false;

    public static void StartOrUpdate(Context context, string statusText = "Valley Duo is running in the background")
    {
        try
        {
            var intent = new Intent(context, typeof(KeepAliveService));
            intent.PutExtra(ExtraStatus, statusText);
            // Starting it as a foreground service is a promise that Android crashes the app over if it is stopped early or
            // comes up late. That is only needed when the app isn't on screen.
            try { context.StartService(intent); }
            catch (Java.Lang.IllegalStateException) when (Build.VERSION.SdkInt >= BuildVersionCodes.O) { context.StartForegroundService(intent); }
        }
        catch (Exception ex)
        {
            Android.Util.Log.Warn("ValleyDuo.KeepAlive", $"StartOrUpdate skipped: {ex.Message}");
        }
    }

    public static void AcquireDownloadHold(Context context, string statusText)
    {
        System.Threading.Interlocked.Increment(ref _activeDownloadRefs);
        StartOrUpdate(context, statusText);
    }

    public static void ReleaseDownloadHold(Context context)
    {
        int rem = System.Threading.Interlocked.Decrement(ref _activeDownloadRefs);
        if (rem < 0) System.Threading.Interlocked.Exchange(ref _activeDownloadRefs, 0);
        SyncWithConfig(context);
    }

    public static void SyncWithConfig(Context context)
    {
        if (IsWanted)
        {
            StartOrUpdate(context, _activeDownloadRefs > 0
                ? "Download active — keeping Valley Duo awake"
                : "Keep App Running active");
        }
        else
        {
            Stop();
        }
    }

    private static bool IsWanted => Volatile.Read(ref _activeDownloadRefs) > 0 || (ConfigManager.Current.KeepAppRunning && !_appClosed);

    /// <summary>Ends the service, but not if another start is on its way: that one looks at <see cref="IsWanted"/> itself.</summary>
    private static void Stop()
    {
        try { if (_instance is { } service) service.StopSelfResult(service._lastStartId); }
        catch { }
    }

    public override IBinder? OnBind(Intent? intent) => null;

    public override void OnCreate()
    {
        base.OnCreate();
        EnsureChannel();
        AcquireLocks();
        IsRunning = true;
        _instance = this;
    }

    public override StartCommandResult OnStartCommand(Intent? intent, StartCommandFlags flags, int startId)
    {
        _lastStartId = startId;
        var status = intent?.GetStringExtra(ExtraStatus) ?? "Valley Duo is active";
        var notif = BuildNotification(status);
        try
        {
            if (Build.VERSION.SdkInt >= BuildVersionCodes.Q)
                StartForeground(NotificationId, notif, ForegroundService.TypeDataSync);
            else
                StartForeground(NotificationId, notif);
        }
        catch (Exception ex)
        {
            Android.Util.Log.Warn("ValleyDuo.KeepAlive", $"StartForeground warning: {ex.Message}");
        }
        HoldGame();
        if (!IsWanted) Stop();
        // If Android ends the app, whatever this kept awake is gone too, so there is nothing to come back for.
        return StartCommandResult.NotSticky;
    }

    /// <summary>Android 15 and later allow this kind of service six hours a day, then crash the app if it doesn't stop.</summary>
    public override void OnTimeout(int startId, ForegroundService fgsType) => StopSelf();

    /// <summary>The app was swiped away: stop using battery, unless something is still downloading.</summary>
    public override void OnTaskRemoved(Intent? rootIntent)
    {
        base.OnTaskRemoved(rootIntent);
        _appClosed = true; // or the launcher, closing after this, would start it again
        if (!IsWanted) Stop();
    }

    private sealed class GameConnection : Java.Lang.Object, IServiceConnection
    {
        public void OnServiceConnected(ComponentName? name, IBinder? service) { }
        public void OnServiceDisconnected(ComponentName? name) { }
    }

    private GameConnection? _game;

    /// <summary>
    /// Shares this service's protection with the game. It never starts the game: the connection waits until the game is
    /// there. One that was used by an earlier game is dead, so this makes a new one every time the launcher is opened.
    /// </summary>
    private void HoldGame()
    {
        LetGoOfGame();
        var connection = new GameConnection();
        try
        {
            BindService(new Intent(this, typeof(GameHoldService)), connection, Bind.None);
            _game = connection;
        }
        catch (Exception ex) { Android.Util.Log.Warn("ValleyDuo.KeepAlive", $"The game isn't held: {ex.Message}"); }
    }

    private void LetGoOfGame()
    {
        try { if (_game != null) UnbindService(_game); } catch { }
        _game = null;
    }

    public override void OnDestroy()
    {
        LetGoOfGame();
        IsRunning = false;
        _instance = null;
        ReleaseLocks();
        base.OnDestroy();
    }

    private void AcquireLocks()
    {
        try
        {
            var pm = GetSystemService(PowerService) as PowerManager;
            _wakeLock = pm?.NewWakeLock(WakeLockFlags.Partial, "ValleyDuo:KeepAlive");
            if (_wakeLock != null)
            {
                _wakeLock.SetReferenceCounted(false);
                _wakeLock.Acquire();
            }
        }
        catch { }

        try
        {
            var wm = ApplicationContext?.GetSystemService(WifiService) as WifiManager;
            var mode = Build.VERSION.SdkInt >= BuildVersionCodes.Q ? Android.Net.WifiMode.FullLowLatency : Android.Net.WifiMode.FullHighPerf;
            _wifiLock = wm?.CreateWifiLock(mode, "ValleyDuo:Wifi");
            if (_wifiLock != null)
            {
                _wifiLock.SetReferenceCounted(false);
                _wifiLock.Acquire();
            }
        }
        catch { }
    }

    private void ReleaseLocks()
    {
        try { if (_wakeLock?.IsHeld == true) _wakeLock.Release(); } catch { }
        try { if (_wifiLock?.IsHeld == true) _wifiLock.Release(); } catch { }
        _wakeLock = null;
        _wifiLock = null;
    }

    private void EnsureChannel()
    {
        if (Build.VERSION.SdkInt < BuildVersionCodes.O) return;
        var nm = GetSystemService(NotificationService) as NotificationManager;
        if (nm == null) return;
        var ch = new NotificationChannel(ChannelId, "Valley Duo Background Tasks", NotificationImportance.Low)
        {
            Description = "Keeps downloads and Valley Duo active while screens are off or dimmed."
        };
        ch.SetShowBadge(false);
        nm.CreateNotificationChannel(ch);
    }

    private Notification BuildNotification(string text)
    {
        var launchIntent = new Intent(this, typeof(MainActivity));
        // The same request as tapping the app icon, so it goes back to the game if that is open instead of closing it.
        launchIntent.SetAction(Intent.ActionMain);
        launchIntent.AddCategory(Intent.CategoryLauncher);
        launchIntent.AddFlags(ActivityFlags.NewTask | ActivityFlags.ResetTaskIfNeeded);
        var pending = PendingIntent.GetActivity(
            this, 0, launchIntent,
            PendingIntentFlags.UpdateCurrent | PendingIntentFlags.Immutable);

        var builder = Build.VERSION.SdkInt >= BuildVersionCodes.O
            ? new Notification.Builder(this, ChannelId)
            : new Notification.Builder(this);

        builder.SetContentTitle("Valley Duo")
            .SetContentText(text)
            .SetSmallIcon(Resource.Mipmap.ic_launcher)
            .SetOngoing(true)
            .SetOnlyAlertOnce(true)
            .SetContentIntent(pending);

        return builder.Build();
    }
}
