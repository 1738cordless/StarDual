using System;
using System.IO;
using System.Linq;
using HarmonyLib;
using StardewModdingAPI;
using StardewModdingAPI.Events;
using StardewValley;

namespace ValleyDuo;

public sealed class ModEntry : Mod
{
    ModConfig config;
    Shell shell;
    Renderer renderer;
    Bumpers bumpers;
    ISecondScreen screen;
    bool standingAside, closing;

    public override void Entry(IModHelper helper)
    {
        config = helper.ReadConfig<ModConfig>();
        config.TabOrder ??= new();
        config.HiddenTabs ??= new();

        // Migrate settings if an older Stardual folder is still present.
        if (helper.ModRegistry.IsLoaded("Cordless.Stardual"))
        {
            standingAside = true;
            BringSettings();
            Monitor.Log("The old Stardual mod is still installed. Delete the Stardual folder from your Mods folder and start again to use Valley Duo, its new version. Your settings have been copied.", LogLevel.Warn);
            return;
        }

        // Two mods drawing on one screen only fight each other.
        string other = helper.ModRegistry.GetAll().Select(m => m.Manifest).FirstOrDefault(m => m.UniqueID != ModManifest.UniqueID
            && new[] { "StardualValley", "DualScreen", "DuoValley" }.Any(n => m.UniqueID.Contains(n, StringComparison.OrdinalIgnoreCase)))?.Name;
        if (other != null && !config.IgnoreOtherDualScreenMods)
        {
            standingAside = true;
            Monitor.Log($"{other} is installed and also uses the second screen, so Valley Duo is staying off. Remove {other} from your Mods folder to use Valley Duo.", LogLevel.Warn);
            return;
        }

        Theme.Setup(helper, Monitor);
        shell = new Shell(helper, Monitor, config);
        renderer = new Renderer(Monitor, config, shell);
        bumpers = new Bumpers(shell, config);
        screen = NewScreen();
        helper.Events.GameLoop.GameLaunched += OnLaunched;
        helper.Events.GameLoop.UpdateTicked += OnTicked;
        helper.Events.GameLoop.SaveLoaded += (_, _) => { if (Main) shell.NewDay(); };
        helper.Events.GameLoop.DayStarted += (_, _) => { if (Main) shell.NewDay(); };
        helper.Events.GameLoop.ReturnedToTitle += (_, _) => { if (Main) shell.Forget(); };
    }

    /// <summary>Copies the settings of the old mod, which is the one in use as long as it is installed.</summary>
    void BringSettings()
    {
        try
        {
            string mine = Path.Combine(Helper.DirectoryPath, "config.json"), old = Path.Combine(Helper.DirectoryPath, "..", "Stardual", "config.json");
            if (File.Exists(old)) File.Copy(old, mine, overwrite: true);
        }
        catch (Exception ex) { Monitor.Log($"Couldn't copy the old settings: {ex.Message}", LogLevel.Debug); }
    }

    ISecondScreen NewScreen()
    {
#if ANDROID_SCREEN
        return new AndroidScreen(Monitor);
#else
        return new TestScreen(Monitor, Helper, shell);
#endif
    }

    /// <summary>In split-screen co-op the second screen belongs to the first player.</summary>
    static bool Main => Context.ScreenId == 0;

    void OnLaunched(object sender, GameLaunchedEventArgs e)
    {
        HudPatches.Apply(new Harmony(ModManifest.UniqueID), Monitor, Helper, config, bumpers, () => !closing && screen.Ready);
        BinControls.Apply(new Harmony(ModManifest.UniqueID), Monitor, Helper, shell, () => !closing && screen.Ready);
        ConfigMenu.Register(Helper, ModManifest, config, shell);
        try { screen.Open(); }
        catch (Exception ex) { Monitor.Log($"Couldn't open the second screen: {ex}", LogLevel.Error); }
    }

    int lastTicks, readyTicks, waitedTicks;
    bool revealed;

    /// <summary>Shows the second screen once the title or a farm is on it. A plain "Loading" would only flash by.</summary>
    void Reveal()
    {
        if (revealed) return;
        waitedTicks++;
        if (!shell.Loading) readyTicks++;
        if (readyTicks < 15 && waitedTicks < 600) return;
        revealed = true;
        renderer.Flush(screen);
        screen.Reveal();
    }

    void OnTicked(object sender, UpdateTickedEventArgs e)
    {
        if (standingAside || closing || !Main) return;
        BinControls.Tick();
        if (Game1.quit) { closing = true; screen.Close(endApp: true); return; }
        if (!screen.Ready) { shell.TopIsWhole(); return; }
        if (Shell.BetweenNightMenus) return;
        try
        {
            shell.OwnsMoneySound = HudPatches.HidesClock;
            if (HudPatches.HidesClock) shell.RunHiddenClock((int)Game1.currentGameTime.ElapsedGameTime.TotalMilliseconds);
            bumpers.Tick();
            while (screen.TryGetTouch(out var touch)) shell.Touch(touch);
            shell.Tick();
            if (shell.Freezing) renderer.Flush(screen);
            else renderer.Update(screen);
            Reveal();
        }
        catch (Exception ex)
        {
            // Whatever goes wrong down here must never take the game with it.
            Monitor.LogOnce($"The second screen had a problem: {ex}", LogLevel.Error);
            // Don't leave the artwork up waiting for a picture that may never come.
            screen.Reveal();
        }
        lastTicks = Game1.ticks;
    }
}
