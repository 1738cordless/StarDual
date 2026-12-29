using System;
using System.IO;
using System.Linq;
using System.Threading;
using Android.OS;

namespace ValleyDuo.Services;

/// <summary>
/// Notes when Android's main thread stops answering, and what it was doing. After about five seconds of that with a tap or
/// button waiting, Android says the app isn't responding, and its own report can't be read without a PC.
/// </summary>
public static class FreezeLog
{
    private const int StuckMs = 3000, KeepChars = 60_000;
    private static int _started;

    /// <param name="who">Which half of the app this is. The game and the launcher are separate processes.</param>
    public static void Start(string who)
    {
        if (Interlocked.Exchange(ref _started, 1) == 1) return;
        new System.Threading.Thread(() => Watch(who)) { IsBackground = true, Name = "ValleyDuo freeze log" }.Start();
    }

    private static void Watch(string who)
    {
        var main = Looper.MainLooper!;
        var handler = new Handler(main);
        while (true)
        {
            using var answered = new ManualResetEventSlim(false);
            handler.Post(answered.Set);
            // The second, short wait is for when Android had put the whole app to sleep: then nothing was stuck.
            if (!answered.Wait(StuckMs) && !answered.Wait(300))
            {
                var began = DateTime.Now.AddMilliseconds(-StuckMs);
                var stack = string.Join("\n", main.Thread.GetStackTrace().Select(frame => $"    at {frame}"));
                answered.Wait();
                Write($"{began:yyyy-MM-dd HH:mm:ss} {who}: no answer for {(DateTime.Now - began).TotalSeconds:0.0} s\n{stack}\n");
            }
            System.Threading.Thread.Sleep(1000);
        }
    }

    private static void Write(string text)
    {
        Android.Util.Log.Warn("ValleyDuo.Freeze", text);
        try
        {
            var file = Path.Combine(AppPaths.Logs, "freeze-info.txt");
            if (File.Exists(file) && new FileInfo(file).Length > KeepChars) File.WriteAllText(file, text);
            else File.AppendAllText(file, text);
        }
        catch { }
    }
}
