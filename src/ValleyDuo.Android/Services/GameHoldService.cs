using Android.App;
using Android.Content;
using Android.OS;

namespace ValleyDuo.Services;

/// <summary>
/// Does nothing itself. It runs in the game's process, and <see cref="KeepAliveService"/> connects to it while "Stay awake"
/// is on. Through that connection Android treats the game as just as important as the service, so it isn't closed first.
/// </summary>
[Service(Name = "com.cordless.valleyduo.GameHoldService", Exported = false, Process = ":game")]
public sealed class GameHoldService : Service
{
    public static void Start(Context context)
    {
        try { context.StartService(new Intent(context, typeof(GameHoldService))); }
        catch (Java.Lang.Exception ex) { Android.Util.Log.Warn("ValleyDuo.KeepAlive", $"The game isn't held: {ex.Message}"); }
    }

    public static void Stop(Context context)
    {
        try { context.StopService(new Intent(context, typeof(GameHoldService))); }
        catch (Java.Lang.Exception) { }
    }

    public override IBinder OnBind(Intent? intent) => new Binder();

    public override StartCommandResult OnStartCommand(Intent? intent, StartCommandFlags flags, int startId) => StartCommandResult.NotSticky;

    public override void OnTaskRemoved(Intent? rootIntent) => StopSelf();
}
