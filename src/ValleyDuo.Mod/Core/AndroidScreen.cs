#if ANDROID_SCREEN
using System;
using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using Android.App;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.Hardware.Display;
using Android.Views;
using Android.Widget;
using StardewModdingAPI;

namespace ValleyDuo;

/// <summary>Android's side of the second screen: a Presentation window holding one ImageView. The way it shows
/// frames, stays unfocused and ends the app on Exit comes from Thor Dual Screen by Hung (GPL-3.0).</summary>
public sealed class AndroidScreen : ISecondScreen
{
    readonly IMonitor monitor;
    const int LateMs = 700;
    readonly ConcurrentQueue<(TouchPoint point, long at)> touches = new();
    readonly object gate = new();

    Activity activity;
    Android.OS.Handler ui;
    Java.Lang.Runnable pushFrame, watch;
    Presentation window;
    ImageView view;
    volatile bool paused, closed;
    volatile int width, height;
    bool toldNoScreen;

    // The Valley Duo app keeps its artwork on this screen while the game loads and leaves a message to call once this
    // window has faded in over it. The names are also in the app's GameActivity.cs. Other launchers leave nothing.
    const string ScreenReady = "ValleyDuo.SecondScreenReady", ScreenFadeMs = "ValleyDuo.SecondScreenFadeMs", ScreenTaken = "ValleyDuo.SecondScreenTaken";
    readonly Action artworkDone = AppDomain.CurrentDomain.GetData(ScreenReady) as Action;
    volatile bool revealed;

    // Three frames: one on screen, one being copied by Android, one the game is filling.
    sealed class Frame { public byte[] Pixels = Array.Empty<byte>(); public int W, H, For; public Bitmap Bitmap; public BitmapDrawable Drawable; public Java.Nio.ByteBuffer Direct; }
    readonly Frame[] frames = { new(), new(), new() };
    int writing;
    int pushing;
    volatile int copying = -1;
    volatile int ready = -1;

    public AndroidScreen(IMonitor monitor) => this.monitor = monitor;

    public bool Ready => !closed && !paused && width > 0 && height > 0;
    public int Width => width;
    public int Height => height;

    public void Open()
    {
        AppDomain.CurrentDomain.SetData(ScreenTaken, true);
        activity = Microsoft.Xna.Framework.Game.Activity;
        if (activity == null) { monitor.Log("No Android activity found, so there is no second screen to open.", LogLevel.Warn); return; }
        Microsoft.Xna.Framework.AndroidGameActivity.Paused += (_, _) => { paused = true; OnUi(() => window?.Hide()); };
        Microsoft.Xna.Framework.AndroidGameActivity.Resumed += (_, _) => { paused = false; OnUi(() => window?.Show()); };
        activity.RunOnUiThread(() =>
        {
            try
            {
                ui = new Android.OS.Handler(Android.OS.Looper.MainLooper!);
                pushFrame = new Java.Lang.Runnable(PushFrame);
                watch = new Java.Lang.Runnable(Watch);
                TryOpenWindow();
                ui.PostDelayed(watch, 500);
            }
            catch (Exception ex) { monitor.Log($"Couldn't open the second screen: {ex}", LogLevel.Error); }
        });
    }

    void OnUi(Action action) => activity?.RunOnUiThread(() =>
    {
        try { if (!closed) action(); }
        catch (Exception ex) { monitor.LogOnce($"Second screen window: {ex}", LogLevel.Warn); }
    });

    /// <summary>The display to use: a presentation display that isn't the one the game is on.</summary>
    Display FindDisplay()
    {
        var dm = (DisplayManager)activity.GetSystemService(Android.Content.Context.DisplayService);
        int mine = -1;
        try { mine = activity.WindowManager?.DefaultDisplay?.DisplayId ?? -1; } catch (Exception) { }
        foreach (var d in dm.GetDisplays(DisplayManager.DisplayCategoryPresentation) ?? Array.Empty<Display>())
            if (d.DisplayId != mine) return d;
        // The game was started on the second screen itself: use the main one.
        if (mine > 0)
            foreach (var d in dm.GetDisplays() ?? Array.Empty<Display>())
                if (d.DisplayId == 0) return d;
        return null;
    }

    void TryOpenWindow()
    {
        var display = FindDisplay();
        if (display == null)
        {
            if (!toldNoScreen) monitor.Log("No second screen found. The game's own HUD stays as it is; if a screen is connected later it will be used.", LogLevel.Info);
            toldNoScreen = true;
            return;
        }
        var w = new Presentation(activity, display);
        // Never take key focus: the pad must keep driving the game.
        w.Window.AddFlags(WindowManagerFlags.NotFocusable);
        var v = new ImageView(activity) { Focusable = false, FocusableInTouchMode = false };
        if (Android.OS.Build.VERSION.SdkInt >= Android.OS.BuildVersionCodes.O)
        {
            v.DefaultFocusHighlightEnabled = false;
            if (w.Window?.DecorView != null)
                w.Window.DecorView.DefaultFocusHighlightEnabled = false;
        }
        v.SetScaleType(ImageView.ScaleType.FitXy);
        // Nothing to see of this window until Reveal, when there is artwork behind it.
        bool waiting = artworkDone != null && !revealed;
        if (waiting)
        {
            w.Window.SetFormat(Format.Translucent);
            w.Window.SetBackgroundDrawable(new ColorDrawable(Android.Graphics.Color.Transparent));
            v.Alpha = 0f;
        }
        v.SetBackgroundColor(Android.Graphics.Color.Black);
        v.Touch += OnTouch;
        w.SetContentView(v);
        w.Window.SetLayout(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent);
        w.Show();
        window = w; view = v;
        monitor.Log($"Second screen open on display {display.DisplayId}.", LogLevel.Debug);
    }

    public void Reveal()
    {
        if (revealed) return;
        revealed = true;
        if (artworkDone == null) return;
        OnUi(() =>
        {
            if (view == null) { artworkDone(); return; }
            int ms = AppDomain.CurrentDomain.GetData(ScreenFadeMs) is int wanted ? wanted : 0;
            view.Animate().Alpha(1f).SetDuration(ms).WithEndAction(new Java.Lang.Runnable(() => artworkDone())).Start();
        });
    }

    void OnTouch(object sender, global::Android.Views.View.TouchEventArgs e)
    {
        // Handled here, so the game never sees it and keeps its controller prompts.
        e.Handled = true;
        if (sender is not global::Android.Views.View v || v.Width <= 0 || e.Event == null) return;
        var kind = e.Event.ActionMasked switch
        {
            MotionEventActions.Down => TouchKind.Down,
            MotionEventActions.Move => TouchKind.Move,
            MotionEventActions.Up => TouchKind.Up,
            MotionEventActions.Cancel => TouchKind.Cancel,
            _ => (TouchKind?)null,
        };
        if (kind is TouchKind k) touches.Enqueue((new(k, e.Event.GetX() / v.Width, e.Event.GetY() / v.Height), e.Event.EventTime));
    }

    /// <summary>Twice a second on Android's own thread: notices the game closing, the display going away or coming
    /// back, and the window being resized or turned.</summary>
    void Watch()
    {
        if (closed) return;
        try
        {
            if (activity.IsFinishing || activity.IsDestroyed) { Close(false); return; }
            if (window != null && !paused && !window.IsShowing)
            {
                // Android closes the window by itself when its display is unplugged.
                monitor.Log("The second screen went away; the HUD is back on the top screen.", LogLevel.Info);
                Drop();
            }
            if (window == null && !paused) TryOpenWindow();
            width = view?.Width ?? 0;
            height = view?.Height ?? 0;
        }
        catch (Exception ex) { monitor.LogOnce($"Watching the second screen failed: {ex}", LogLevel.Warn); }
        ui.PostDelayed(watch, 500);
    }

    void Drop()
    {
        width = height = 0;
        view = null;
        try { window?.Dismiss(); } catch (Exception) { }
        window = null;
    }

    public bool TryGetTouch(out TouchPoint touch)
    {
        bool any = touches.TryDequeue(out var next);
        touch = next.point with { Late = any && Android.OS.SystemClock.UptimeMillis() - next.at > LateMs };
        return any;
    }

    public byte[] Borrow(int w, int h)
    {
        Frame f;
        lock (gate)
        {
            int r = ready, c = copying;
            writing = r != 0 && c != 0 ? 0 : r != 1 && c != 1 ? 1 : 2;
            f = frames[writing];
            if (f.Pixels.Length != w * h * 4) f.Pixels = new byte[w * h * 4];
            f.W = w; f.H = h;
        }
        return f.Pixels;
    }

    public void Show(int w, int h)
    {
        lock (gate) ready = writing;
        // One waiting push is enough: it always shows the newest frame.
        if (System.Threading.Interlocked.Exchange(ref pushing, 1) == 0) ui?.Post(pushFrame);
    }

    void PushFrame()
    {
        System.Threading.Interlocked.Exchange(ref pushing, 0);
        var v = view;
        if (closed || v == null) return;
        int i;
        lock (gate) i = copying = ready;
        if (i < 0) return;
        var f = frames[i];
        try
        {
            lock (gate)
            {
                if (f.Bitmap == null || f.Bitmap.Width != f.W || f.Bitmap.Height != f.H || f.For != v.Width)
                {
                    f.Bitmap = Bitmap.CreateBitmap(f.W, f.H, Bitmap.Config.Argb8888);
                    f.For = v.Width;
                    f.Drawable = new BitmapDrawable(activity.Resources, f.Bitmap);
                    // Pixel art stays sharp when the frame is exactly half, one or two times the screen; smooth it otherwise.
                    f.Drawable.SetFilterBitmap(v.Width % f.W != 0 && f.W % Math.Max(1, v.Width) != 0);
                    f.Direct = Java.Nio.ByteBuffer.AllocateDirect(f.Pixels.Length);
                }
                Marshal.Copy(f.Pixels, 0, Android.Runtime.JNIEnv.GetDirectBufferAddress(f.Direct.Handle), f.Pixels.Length);
            }
            f.Direct.Rewind();
            f.Bitmap.CopyPixelsFromBuffer(f.Direct);
            v.SetImageDrawable(f.Drawable);
            v.Invalidate();
        }
        catch (Exception ex) { monitor.LogOnce($"Showing a frame on the second screen failed: {ex}", LogLevel.Error); }
        finally { copying = -1; }
    }

    public void Close(bool endApp)
    {
        if (closed) return;
        activity?.RunOnUiThread(() => { try { Drop(); } catch (Exception) { } });
        closed = true;
        if (!endApp) return;
        // The title screen's Exit only closes the game's own screen; Cinderbox keeps the process and its music
        // going. Nothing is in progress on the title, so end the app once SMAPI has written its log.
        System.Threading.Tasks.Task.Delay(1500).ContinueWith(_ => Android.OS.Process.KillProcess(Android.OS.Process.MyPid()));
    }
}
#endif
