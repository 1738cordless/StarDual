using System;
using System.Diagnostics;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewValley;

namespace ValleyDuo;

/// <summary>Draws the shell with the game's own graphics device and hands the pixels to the second screen. Reading a
/// picture back from the graphics chip takes time, so it only happens when something changed, always for the frame
/// before (which is finished by then), and never more often than the device can take without slowing the game.</summary>
public sealed class Renderer
{
    readonly IMonitor monitor;
    readonly ModConfig config;
    readonly Shell shell;
    readonly RenderTarget2D[] targets = new RenderTarget2D[2];
    readonly bool[] drawnOn = new bool[2];
    readonly Stopwatch clock = Stopwatch.StartNew();
    SpriteBatch batch;
    int flip, owed, lastKey, screenW, screenH, w, h;
    bool half;
    double nextAt, cost;

    public Renderer(IMonitor monitor, ModConfig config, Shell shell) { this.monitor = monitor; this.config = config; this.shell = shell; }

    public void Update(ISecondScreen screen)
    {
        if (screen.Width != screenW || screen.Height != screenH || half != config.HalfResolution)
        {
            screenW = screen.Width; screenH = screen.Height; half = config.HalfResolution;
            (w, h) = shell.Layout(screenW, screenH, half);
            for (int i = 0; i < 2; i++) { targets[i]?.Dispose(); targets[i] = null; }
            owed = 2;
            monitor.Log($"Second screen is {screenW}x{screenH}: drawing {w}x{h}.", LogLevel.Trace);
        }

        try { if (Theme.Refresh(config)) owed = 2; }
        catch (Exception ex) { monitor.LogOnce($"Colours: {ex}", LogLevel.Error); }

        int interval = shell.Interval;
        bool due = interval > 0 && Game1.ticks % interval == 0 || Game1.ticks % 600 == 0;
        if (Game1.ticks % 2 == 0)
        {
            int key = shell.StateKey();
            // Two frames per change: the one read back is always the one before.
            if (key != lastKey) { lastKey = key; owed = 2; }
        }
        if (owed == 0 && !due) return;
        double now = clock.Elapsed.TotalMilliseconds;
        if (now < nextAt) { if (due && owed == 0) owed = 1; return; }
        if (owed > 0) owed--;
        Render(screen);
        double took = clock.Elapsed.TotalMilliseconds - now;
        cost = cost == 0 ? took : cost * 0.9 + took * 0.1;
        // At most about a sixth of the game's time goes to the second screen, or a third while the map is being moved.
        nextAt = now + Math.Min(200, cost * (shell.Lively ? 3 : 6));
        if (config.Diagnostics) Note(took);
    }

    /// <summary>Shows the current picture right away. Each picture normally appears one drawing late, so this draws twice.</summary>
    public void Flush(ISecondScreen screen)
    {
        if (w == 0 || h == 0 || screen.Width != screenW || screen.Height != screenH) { Update(screen); return; }
        Render(screen);
        Render(screen);
        owed = 0;
    }

    void Render(ISecondScreen screen)
    {
        double start = clock.Elapsed.TotalMilliseconds;
        var gd = Game1.graphics.GraphicsDevice;
        if (batch == null || batch.IsDisposed) batch = new SpriteBatch(gd);
        flip ^= 1;
        var draw = Target(gd, flip);
        var read = Target(gd, flip ^ 1);

        var oldTargets = gd.GetRenderTargets();
        var oldViewport = gd.Viewport;
        var oldScissor = gd.ScissorRectangle;
        // The title runs on from the top screen, so it keeps the same colours as up there.
        if (!shell.OnTitle) Theme.Begin();
        try
        {
            try { shell.Prepare(gd, batch); }
            catch (Exception ex) { monitor.LogOnce($"Item details failed: {ex}", LogLevel.Error); }
            gd.SetRenderTarget(draw);
            gd.Clear(Color.Black);
            shell.Draw(batch);
        }
        finally
        {
            Theme.End();
            gd.SetRenderTargets(oldTargets);
            gd.Viewport = oldViewport;
            gd.ScissorRectangle = oldScissor;
        }
        // The first time round the other target is still empty, and an empty one can hold anything on Android.
        bool first = !drawnOn[flip ^ 1];
        drawnOn[flip] = true;
        if (first) return;
        double drawn = clock.Elapsed.TotalMilliseconds;
        read.GetData(screen.Borrow(w, h));
        double fetched = clock.Elapsed.TotalMilliseconds;
        screen.Show(w, h);
        if (config.Diagnostics && clock.Elapsed.TotalMilliseconds - start > 30)
            monitor.Log($"[{shell.ShowingName}] slow frame at tick {Game1.ticks}: drawing {drawn - start:0} ms, reading back {fetched - drawn:0} ms, showing {clock.Elapsed.TotalMilliseconds - fetched:0} ms.", LogLevel.Info);
    }

    RenderTarget2D Target(GraphicsDevice gd, int i)
    {
        if (targets[i] == null || targets[i].IsDisposed)
        {
            targets[i]?.Dispose();
            targets[i] = new RenderTarget2D(gd, w, h, false, SurfaceFormat.Color, DepthFormat.None, 0, RenderTargetUsage.PreserveContents);
            drawnOn[i] = false;
        }
        return targets[i];
    }

    int frames;
    double total, worst, noteAt;

    void Note(double took)
    {
        frames++; total += took; worst = Math.Max(worst, took);
        double now = clock.Elapsed.TotalMilliseconds;
        if (now < noteAt) return;
        monitor.Log($"[{shell.ShowingName}] {frames} frames in ten seconds, {total / frames:0.0} ms each, worst {worst:0.0} ms.", LogLevel.Info);
        frames = 0; total = worst = 0; noteAt = now + 10000;
    }
}
