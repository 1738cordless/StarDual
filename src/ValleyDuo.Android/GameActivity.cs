using System;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Android.App;
using Android.Content;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.OS;
using Android.Views;
using Android.Widget;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using ValleyDuo.GameHost;
using ValleyDuo.Services;
using ValleyDuo.UI;
using Path = System.IO.Path;

namespace ValleyDuo;

/// <summary>
/// Fullscreen dedicated game Activity running in android:process=":game".
/// Launches Desktop Stardew Valley 1.6.15 via SMAPI-For-Cinderbox (or Vanilla),
/// mounts our unified input / VirtualJoypad overlay, forwards lifecycle events to
/// MonoGame's AndroidGameActivity (so the bundled Valley Duo dual-screen companion mod
/// opens its Presentation window on Display 2 seamlessly), and exits cleanly on quit.
/// </summary>
[Activity(
    Name = "com.cordless.valleyduo.GameActivity",
    Label = "Valley Duo — Stardew Valley",
    Process = ":game",
    ScreenOrientation = Android.Content.PM.ScreenOrientation.SensorLandscape,
    Theme = "@style/ValleyDuoGameTheme",
    LaunchMode = Android.Content.PM.LaunchMode.SingleTask,
    ConfigurationChanges = Android.Content.PM.ConfigChanges.Orientation
        | Android.Content.PM.ConfigChanges.ScreenSize
        | Android.Content.PM.ConfigChanges.SmallestScreenSize
        | Android.Content.PM.ConfigChanges.ScreenLayout
        | Android.Content.PM.ConfigChanges.Keyboard
        | Android.Content.PM.ConfigChanges.KeyboardHidden
        | Android.Content.PM.ConfigChanges.Navigation
        | Android.Content.PM.ConfigChanges.UiMode
        | Android.Content.PM.ConfigChanges.Density)]
public class GameActivity : AndroidGameActivity
{
    public const string ExtraUseSmapi = "use_smapi";

    private FrameLayout? _rootOverlayHost;
    private VirtualJoypadOverlayView? _joypadOverlay;
    private LinearLayout? _loadingOverlay;
    private TextView? _loadingMessage;
    private TextView? _loadingCounts;
    private ProgressBar? _loadingBar;
    private Button? _doneAdjustBtn;

    private bool _launched;
    private bool _isLoadingVisible = true;

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);

        ConfigureImmersiveDisplay();
        AppPaths.EnsureDirectories();
        ConfigManager.Load();
        TitleContainer.ExternalContentRoot = AppPaths.GameContent;
        AssemblyResolverHost.Install(this);

        // Build initial loading screen view
        _loadingOverlay = BuildLoadingOverlay();
        SetContentView(_loadingOverlay);

        bool useSmapi = Intent?.GetBooleanExtra(ExtraUseSmapi, ConfigManager.Current.LaunchWithSmapi) ?? true;
        StartGameAsync(useSmapi);
    }

    private void ConfigureImmersiveDisplay()
    {
        Window?.AddFlags(WindowManagerFlags.KeepScreenOn);
        if (Build.VERSION.SdkInt >= BuildVersionCodes.P && ConfigManager.Current.EnableFullscreenCutout)
        {
            var lp = Window?.Attributes;
            if (lp != null)
            {
                lp.LayoutInDisplayCutoutMode = LayoutInDisplayCutoutMode.ShortEdges;
                Window!.Attributes = lp;
            }
        }
        ApplyImmersiveSystemUi();
    }

    private void ApplyImmersiveSystemUi()
    {
        try
        {
            if (Build.VERSION.SdkInt >= BuildVersionCodes.R)
            {
                Window?.SetDecorFitsSystemWindows(false);
                var ctrl = Window?.InsetsController;
                if (ctrl != null)
                {
                    ctrl.Hide(WindowInsets.Type.StatusBars() | WindowInsets.Type.NavigationBars());
                    ctrl.SystemBarsBehavior = (int)WindowInsetsControllerBehavior.ShowTransientBarsBySwipe;
                }
            }
            else
            {
                var uiOpts = (StatusBarVisibility)(
                    SystemUiFlags.LayoutStable | SystemUiFlags.LayoutHideNavigation |
                    SystemUiFlags.LayoutFullscreen | SystemUiFlags.HideNavigation |
                    SystemUiFlags.Fullscreen | SystemUiFlags.ImmersiveSticky);
                if (Window?.DecorView != null)
                    Window.DecorView.SystemUiVisibility = uiOpts;
            }
        }
        catch { }
    }

    public override void OnWindowFocusChanged(bool hasFocus)
    {
        base.OnWindowFocusChanged(hasFocus);
        if (hasFocus) ApplyImmersiveSystemUi();
    }

    /// <summary>
    /// Overrides SetContentView so when SMAPI/MonoGame attaches the game SurfaceView,
    /// Valley Duo wraps it cleanly with our VirtualJoypadOverlay + live Loading Overlay.
    /// </summary>
    public override void SetContentView(View? view)
    {
        if (view == null || ReferenceEquals(view, _loadingOverlay) || ReferenceEquals(view, _rootOverlayHost))
        {
            base.SetContentView(view);
            return;
        }

        var container = new FrameLayout(this);
        container.SetBackgroundColor(Android.Graphics.Color.Black);

        if (view.Parent is ViewGroup oldParent)
            oldParent.RemoveView(view);
        container.AddView(view, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));

        _joypadOverlay = new VirtualJoypadOverlayView(this)
        {
            Focusable = false,
            FocusableInTouchMode = false
        };
        container.AddView(_joypadOverlay, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));

        // Done Adjusting button (only visible when dragging controls)
        _doneAdjustBtn = new Button(this)
        {
            Text = "Done Adjusting Controls",
            Visibility = ViewStates.Gone,
            Focusable = false,
            FocusableInTouchMode = false
        };
        var doneBg = new GradientDrawable();
        doneBg.SetColor(Android.Graphics.Color.ParseColor("#DF9841"));
        doneBg.SetCornerRadius(24f);
        _doneAdjustBtn.Background = doneBg;
        _doneAdjustBtn.SetTextColor(Android.Graphics.Color.ParseColor("#1B1206"));
        _doneAdjustBtn.Click += (_, _) =>
        {
            if (_joypadOverlay != null)
            {
                _joypadOverlay.IsAdjustMode = false;
                _joypadOverlay.Invalidate();
            }
            _doneAdjustBtn.Visibility = ViewStates.Gone;
            view.RequestFocus();
        };
        var doneLp = new FrameLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent, GravityFlags.Top | GravityFlags.CenterHorizontal)
        {
            TopMargin = 24
        };
        container.AddView(_doneAdjustBtn, doneLp);

        // Subtle translucent top-center grip pill to switch control style or adjust virtual joypad live
        var quickPill = new TextView(this)
        {
            Text = "•••",
            TextSize = 11f,
            Gravity = GravityFlags.Center,
            Alpha = 0.35f,
            Clickable = true,
            Focusable = false,
            FocusableInTouchMode = false
        };
        quickPill.SetTextColor(Android.Graphics.Color.ParseColor("#F5EAD8"));
        var pillBg = new GradientDrawable();
        pillBg.SetColor(Android.Graphics.Color.ParseColor("#88171411"));
        pillBg.SetCornerRadius(16f);
        quickPill.Background = pillBg;
        quickPill.SetPadding(18, 4, 18, 4);
        quickPill.Click += (_, _) => ShowLiveControlsMenu();
        var qLp = new FrameLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent, GravityFlags.Top | GravityFlags.CenterHorizontal)
        {
            TopMargin = 4
        };
        container.AddView(quickPill, qLp);

        if (_loadingOverlay != null && _isLoadingVisible)
        {
            if (_loadingOverlay.Parent is ViewGroup lp) lp.RemoveView(_loadingOverlay);
            container.AddView(_loadingOverlay, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));
        }

        _rootOverlayHost = container;
        base.SetContentView(container);

        // Ensure MonoGameAndroidGameView keeps hardware gamepad / Retroid Pocket Duo button focus!
        view.Focusable = true;
        view.FocusableInTouchMode = true;
        view.RequestFocus();
        ApplyImmersiveSystemUi();
    }

    private LinearLayout BuildLoadingOverlay()
    {
        var theme = ThemeService.Active;
        var root = new LinearLayout(this)
        {
            Orientation = Orientation.Vertical
        };
        root.SetGravity(GravityFlags.Center);
        root.SetBackgroundColor(theme.Parse(theme.Background));
        root.SetPadding(64, 48, 64, 48);

        var title = new TextView(this)
        {
            Text = "VALLEY DUO",
            TextSize = 26f,
            Gravity = GravityFlags.Center
        };
        title.SetTextColor(theme.Parse(theme.Primary));
        title.SetTypeface(Typeface.DefaultBold, TypefaceStyle.Bold);
        root.AddView(title);

        var subtitle = new TextView(this)
        {
            Text = "Starting Desktop Stardew Valley + SMAPI",
            TextSize = 13f,
            Gravity = GravityFlags.Center
        };
        subtitle.SetTextColor(theme.Parse(theme.TextSecondary));
        subtitle.SetPadding(0, 6, 0, 32);
        root.AddView(subtitle);

        _loadingBar = new ProgressBar(this, null, Android.Resource.Attribute.ProgressBarStyleHorizontal)
        {
            Max = 100,
            Progress = 4
        };
        var barLp = new LinearLayout.LayoutParams(760, ViewGroup.LayoutParams.WrapContent);
        root.AddView(_loadingBar, barLp);

        _loadingMessage = new TextView(this)
        {
            Text = "Preparing runtime...",
            TextSize = 14f,
            Gravity = GravityFlags.Center
        };
        _loadingMessage.SetTextColor(theme.Parse(theme.TextPrimary));
        _loadingMessage.SetPadding(0, 18, 0, 6);
        root.AddView(_loadingMessage);

        _loadingCounts = new TextView(this)
        {
            Text = "",
            TextSize = 12f,
            Gravity = GravityFlags.Center
        };
        _loadingCounts.SetTextColor(theme.Parse(theme.TextMuted));
        root.AddView(_loadingCounts);

        return root;
    }

    private Task UpdateLoadingOverlayAsync(string message, float progress, int errors, int warnings)
    {
        RunOnUiThread(() =>
        {
            if (_loadingMessage != null) _loadingMessage.Text = message;
            if (_loadingBar != null) _loadingBar.Progress = (int)Math.Clamp(progress * 100f, 0f, 100f);
            if (_loadingCounts != null)
            {
                _loadingCounts.Text = (errors > 0 || warnings > 0)
                    ? $"{errors} error(s)  •  {warnings} warning(s)"
                    : "Valley Duo Dual-Screen Companion active";
            }

            if (progress >= 0.99f || message.Contains("Starting game", StringComparison.OrdinalIgnoreCase))
            {
                _isLoadingVisible = false;
                if (_loadingOverlay != null)
                    _loadingOverlay.Visibility = ViewStates.Gone;
            }
        });
        return Task.CompletedTask;
    }

    private void StartGameAsync(bool useSmapi)
    {
        if (_launched) return;
        _launched = true;

        Task.Run(async () =>
        {
            try
            {
                await UpdateLoadingOverlayAsync("Verifying SMAPI & Stardew Valley files...", 0.05f, 0, 0);

                if (!AppPaths.HasValidGameFiles)
                    throw new FileNotFoundException($"Desktop Stardew Valley files were not found in {AppPaths.GameFiles}.");

                // Ensure MonoGame Game.Activity is bound (AndroidGameActivity.OnCreate already sets it,
                // and its setter is internal, so only invoke the non-public setter if still null).
                if (Game.Activity == null)
                {
                    typeof(Game)
                        .GetProperty("Activity", BindingFlags.Public | BindingFlags.Static)
                        ?.GetSetMethod(nonPublic: true)
                        ?.Invoke(null, new object[] { this });
                }

                // Set working directory & desktop data env BEFORE SMAPI/game touches any paths
                Directory.SetCurrentDirectory(AppPaths.GameFiles);
                System.Environment.SetEnvironmentVariable("XDG_CONFIG_HOME", AppPaths.DesktopRoot);

                if (useSmapi && AppPaths.HasValidSmapi)
                {
                    await LaunchWithSmapiAsync();
                }
                else
                {
                    await LaunchVanillaAsync();
                }
            }
            catch (Exception ex)
            {
                var rootEx = UnwrapException(ex);
                var fullReport = BuildCrashSummary(ex, rootEx);
                Android.Util.Log.Error("ValleyDuo.GameActivity", $"Game launch failed:\n{fullReport}");
                try
                {
                    Directory.CreateDirectory(AppPaths.Logs);
                    File.WriteAllText(Path.Combine(AppPaths.Logs, "last-crash.txt"), $"{DateTime.Now:O}\n{fullReport}");
                }
                catch { }

                RunOnUiThread(() =>
                {
                    var theme = ThemeService.Active;
                    UiKit.ShowModal(
                        this,
                        "Launch Error",
                        $"{rootEx.GetType().Name}",
                        (body, _) =>
                        {
                            var msgTv = UiKit.BodyText(this, theme, rootEx.Message, 13.5f);
                            msgTv.SetTextColor(theme.Parse(theme.TextPrimary));
                            body.AddView(msgTv);

                            var details = FormatCompactDiagnostics(ex, rootEx);
                            if (!string.IsNullOrWhiteSpace(details))
                            {
                                var detTv = new TextView(this)
                                {
                                    Text = details,
                                    TextSize = 11f
                                };
                                detTv.SetTypeface(Typeface.Monospace, TypefaceStyle.Normal);
                                detTv.SetTextColor(theme.Parse(theme.TextMuted));
                                detTv.SetPadding(0, UiKit.Dp(this, 10), 0, 0);
                                body.AddView(detTv);
                            }
                        },
                        new[]
                        {
                            new ModalAction("Copy Crash Log", () =>
                            {
                                try
                                {
                                    var cm = GetSystemService(ClipboardService) as ClipboardManager;
                                    if (cm != null) cm.PrimaryClip = ClipData.NewPlainText("Valley Duo Crash", fullReport);
                                    Toast.MakeText(this, "Crash log copied to clipboard!", ToastLength.Short)?.Show();
                                }
                                catch { }
                            }, DismissOnClick: false),
                            new ModalAction("Return to Launcher", FinishAndKillGameProcess, Primary: true)
                        },
                        cancelable: false,
                        maxWidthDp: 540);
                });
            }
        });
    }

    private static Exception UnwrapException(Exception ex)
    {
        var cur = ex;
        while (cur is TargetInvocationException or TypeInitializationException or AggregateException && cur.InnerException != null)
            cur = cur.InnerException;
        return cur;
    }

    private static string BuildCrashSummary(Exception outer, Exception root)
    {
        var sb = new System.Text.StringBuilder();
        sb.AppendLine($"Root Error: {root.GetType().FullName}: {root.Message}");
        sb.AppendLine($"GameFiles: {AppPaths.GameFiles} (exists={Directory.Exists(AppPaths.GameFiles)})");
        sb.AppendLine($"SmapiInternal: {AppPaths.SmapiInternal} (exists={Directory.Exists(AppPaths.SmapiInternal)})");
        sb.AppendLine();
        sb.AppendLine("--- Root Exception ---");
        sb.AppendLine(root.ToString());
        if (!ReferenceEquals(outer, root))
        {
            sb.AppendLine();
            sb.AppendLine("--- Outer Exception ---");
            sb.AppendLine(outer.ToString());
        }
        return sb.ToString();
    }

    private static string FormatCompactDiagnostics(Exception outer, Exception root)
    {
        var sb = new System.Text.StringBuilder();
        var cur = outer;
        int depth = 0;
        while (cur != null && depth < 5)
        {
            if (!ReferenceEquals(cur, root))
                sb.AppendLine($"[{cur.GetType().Name}] {cur.Message}");
            cur = cur.InnerException;
            depth++;
        }
        if (!string.IsNullOrWhiteSpace(root.StackTrace))
        {
            var lines = root.StackTrace.Split('\n');
            int take = Math.Min(lines.Length, 8);
            for (int i = 0; i < take; i++)
                sb.AppendLine(lines[i].TrimEnd());
        }
        return sb.ToString().Trim();
    }

    private async Task LaunchWithSmapiAsync()
    {
        await UpdateLoadingOverlayAsync("Loading SMAPI 4.5.2.5...", 0.10f, 0, 0);

        var smapiAsm = AssemblyResolverHost.Resolve(new AssemblyName("StardewModdingAPI"))
            ?? throw new FileNotFoundException("Could not load StardewModdingAPI.dll from smapi-internal.");

        // 1. Set SMAPIActivityTool.MainActivity = this
        var activityTool = smapiAsm.GetType("StardewModdingAPI.Mobile.SMAPIActivityTool");
        activityTool?.GetProperty("MainActivity", BindingFlags.Public | BindingFlags.Static)?.SetValue(null, this);

        // 2. Wire SCore.WaitForSurfaceHandler and SCore.LoadingProgressHandler
        var sCoreType = smapiAsm.GetType("StardewModdingAPI.Framework.SCore");
        if (sCoreType != null)
        {
            Action<SurfaceView> waitForSurface = WaitForSurfaceReady;
            sCoreType.GetField("WaitForSurfaceHandler", BindingFlags.Public | BindingFlags.Static)?.SetValue(null, waitForSurface);

            Func<string, float, int, int, Task> progressHandler = UpdateLoadingOverlayAsync;
            sCoreType.GetField("LoadingProgressHandler", BindingFlags.Public | BindingFlags.Static)?.SetValue(null, progressHandler);
        }

        // 3. Wire SmapiAndroidLauncher host callbacks
        // SMAPI 4.5.2.5 exposes OnAfterHarmonyBridgeInitialized; SMAPI 4.5.2.6+ renamed it to OnBeforeSmapiStart.
        // Hook whichever property exists so HostPatches.ApplyBeforeSmapiStart ALWAYS runs at the exact right stage!
        var launcherType = smapiAsm.GetType("StardewModdingAPI.Framework.SmapiAndroidLauncher")
            ?? throw new MissingMemberException("SmapiAndroidLauncher type not found in StardewModdingAPI.dll.");

        var beforeStartHook = new Action(HostPatches.ApplyBeforeSmapiStart);
        var propAfterHarmony = launcherType.GetProperty("OnAfterHarmonyBridgeInitialized", BindingFlags.Public | BindingFlags.Static);
        var propBeforeStart = launcherType.GetProperty("OnBeforeSmapiStart", BindingFlags.Public | BindingFlags.Static);
        if (propAfterHarmony != null) propAfterHarmony.SetValue(null, beforeStartHook);
        if (propBeforeStart != null) propBeforeStart.SetValue(null, beforeStartHook);

        launcherType.GetProperty("OnAfterModsInitialized", BindingFlags.Public | BindingFlags.Static)
            ?.SetValue(null, new Action(() =>
            {
                HostPatches.ApplyAfterModsInitialized();
                _ = UpdateLoadingOverlayAsync("Ready!", 1.0f, 0, 0);
            }));

        // 4. Invoke SmapiAndroidLauncher.Launch(...)
        var launchMethod = launcherType.GetMethod("Launch", BindingFlags.Public | BindingFlags.Static)
            ?? throw new MissingMethodException("SmapiAndroidLauncher.Launch not found.");

        var cfg = ConfigManager.Current;
        var parameters = launchMethod.GetParameters();
        var args = new object?[parameters.Length];
        for (int i = 0; i < parameters.Length; i++)
        {
            args[i] = parameters[i].Name switch
            {
                "gameDlls" => AppPaths.GameFiles,
                "patchDeps" => AppPaths.PatchDeps,
                "smapiInternal" => AppPaths.SmapiInternal,
                "stardewData" => AppPaths.DesktopRoot,
                "smapiLogs" => AppPaths.Logs,
                "saves" => AppPaths.Saves,
                "mods" => AppPaths.Mods,
                "externalRoot" => AppPaths.Root,
                "gameFiles" => AppPaths.GameFiles,
                "isMobile" => false,
                "enableEventProfiling" => cfg.EnableEventProfiling,
                "eventProfilingThreshold" => cfg.EventProfilingThresholdMs,
                "performanceLogging" => cfg.PerformanceLogging,
                "useRawFileCache" => cfg.UseRawFileCache,
                _ => parameters[i].HasDefaultValue ? parameters[i].DefaultValue : null
            };
        }

        launchMethod.Invoke(null, args);
    }

    private async Task LaunchVanillaAsync()
    {
        await UpdateLoadingOverlayAsync("Starting Desktop Stardew Valley (Vanilla)...", 0.25f, 0, 0);
        HostPatches.ApplyBeforeSmapiStart();

        var sdvAsm = AssemblyResolverHost.Resolve(new AssemblyName("Stardew Valley"))
            ?? throw new FileNotFoundException("Could not load Stardew Valley.dll.");
        var runnerType = sdvAsm.GetType("StardewValley.GameRunner")
            ?? throw new TypeLoadException("StardewValley.GameRunner not found.");

        var runner = (Game)Activator.CreateInstance(runnerType)!;
        runnerType.GetField("instance", BindingFlags.Public | BindingFlags.Static)?.SetValue(null, runner);

        var gameView = runner.Services.GetService(typeof(View)) as View;
        if (gameView != null)
        {
            using var setDone = new ManualResetEventSlim(false);
            RunOnUiThread(() =>
            {
                SetContentView(gameView);
                setDone.Set();
            });
            setDone.Wait(5000);
            if (gameView is SurfaceView sv) WaitForSurfaceReady(sv);
        }

        await UpdateLoadingOverlayAsync("Ready!", 1.0f, 0, 0);
        runner.Run();
    }

    private void WaitForSurfaceReady(SurfaceView? surfaceView)
    {
        if (surfaceView?.Holder == null) return;
        if (surfaceView.Holder.Surface?.IsValid == true) return;

        using var latch = new ManualResetEventSlim(false);
        var cb = new SurfaceReadyCallback(latch);
        RunOnUiThread(() =>
        {
            if (surfaceView.Holder.Surface?.IsValid == true)
                latch.Set();
            else
                surfaceView.Holder.AddCallback(cb);
        });
        latch.Wait(TimeSpan.FromSeconds(8));
        RunOnUiThread(() =>
        {
            try { surfaceView.Holder.RemoveCallback(cb); } catch { }
        });
    }

    private sealed class SurfaceReadyCallback : Java.Lang.Object, ISurfaceHolderCallback
    {
        private readonly ManualResetEventSlim _latch;
        public SurfaceReadyCallback(ManualResetEventSlim latch) => _latch = latch;
        public void SurfaceCreated(ISurfaceHolder holder) => _latch.Set();
        public void SurfaceChanged(ISurfaceHolder holder, Format format, int width, int height) => _latch.Set();
        public void SurfaceDestroyed(ISurfaceHolder holder) { }
    }

    public override bool DispatchTouchEvent(MotionEvent? e)
    {
        if (e != null && !_isLoadingVisible && _joypadOverlay != null)
        {
            // Let Done Adjusting button handle taps directly during Adjust Mode
            if (_doneAdjustBtn != null && _doneAdjustBtn.Visibility == ViewStates.Visible)
            {
                int[] loc = new int[2];
                _doneAdjustBtn.GetLocationOnScreen(loc);
                if (e.RawX >= loc[0] && e.RawX <= loc[0] + _doneAdjustBtn.Width &&
                    e.RawY >= loc[1] && e.RawY <= loc[1] + _doneAdjustBtn.Height)
                {
                    return base.DispatchTouchEvent(e);
                }
            }

            if (_joypadOverlay.ProcessDispatchTouchEvent(e))
                return true;
        }
        return base.DispatchTouchEvent(e);
    }

    private void ShowLiveControlsMenu()
    {
        var curStyle = ConfigManager.Current.ControlStyle;
        var opts = new[]
        {
            new ActionMenuOption("Tap to Move (CinderTap)", "Direct touch pathfinding & interaction", () => ApplyLiveStyle("TapToMove", false), Highlight: curStyle == "TapToMove"),
            new ActionMenuOption("Virtual Joypad", "On-screen analog stick & action buttons", () => ApplyLiveStyle("VirtualJoypad", true), Highlight: curStyle == "VirtualJoypad"),
            new ActionMenuOption("Hybrid (Tap + Joypad)", "Tap to interact alongside the virtual stick", () => ApplyLiveStyle("Hybrid", true), Highlight: curStyle == "Hybrid"),
            new ActionMenuOption("Controller Only", "Clean screen for handheld gamepad play", () => ApplyLiveStyle("ControllerOnly", false), Highlight: curStyle == "ControllerOnly"),
            new ActionMenuOption("Adjust Virtual Joypad Positions", "Drag stick and buttons to your preferred spot", () =>
            {
                if (_joypadOverlay != null)
                {
                    _joypadOverlay.IsAdjustMode = true;
                    _joypadOverlay.Invalidate();
                }
                if (_doneAdjustBtn != null) _doneAdjustBtn.Visibility = ViewStates.Visible;
                ApplyImmersiveSystemUi();
            }),
            new ActionMenuOption("Exit to Valley Duo Launcher", "Close Stardew Valley and return to menus", FinishAndKillGameProcess)
        };

        var dlg = UiKit.ShowActionMenu(this, "Valley Duo Controls", "Tap outside or ✕ to resume gameplay", opts);
        dlg.DismissEvent += (_, _) => ApplyImmersiveSystemUi();
    }

    private void ApplyLiveStyle(string style, bool showJoypad)
    {
        Cinderbox.Game.Mobile.Game1Compat.ControlStyle = style;
        ConfigManager.Current.ControlStyle = style;
        ConfigManager.Current.ShowVirtualJoypad = showJoypad;
        ConfigManager.Save();
        _joypadOverlay?.Invalidate();
        ApplyImmersiveSystemUi();
    }

    public override bool DispatchKeyEvent(KeyEvent? e)
    {
        if (e != null && e.KeyCode == Keycode.Back && ConfigManager.Current.BackButtonClosesMenu)
        {
            // Cinderbox 0.8.1 fix: Back button / predictive back gesture sends Escape to SDV instead of closing the app!
            if (e.Action == KeyEventActions.Down)
            {
                Keyboard.BackButtonEscapeActive = true;
            }
            else if (e.Action == KeyEventActions.Up)
            {
                Keyboard.BackButtonEscapeActive = false;
            }
            return true;
        }

        // Detect physical gamepad automatically so Virtual Joypad auto-hides
        if (e != null && (e.Source.HasFlag(InputSourceType.Gamepad) || e.Source.HasFlag(InputSourceType.Joystick)))
        {
            if (!VirtualJoypadOverlayView.PhysicalGamepadDetected)
            {
                VirtualJoypadOverlayView.PhysicalGamepadDetected = true;
                _joypadOverlay?.PostInvalidate();
            }
        }

        return base.DispatchKeyEvent(e);
    }

    public override bool OnGenericMotionEvent(MotionEvent? e)
    {
        if (e != null && (e.Source.HasFlag(InputSourceType.Joystick) || e.Source.HasFlag(InputSourceType.Gamepad)))
        {
            if (!VirtualJoypadOverlayView.PhysicalGamepadDetected)
            {
                VirtualJoypadOverlayView.PhysicalGamepadDetected = true;
                _joypadOverlay?.PostInvalidate();
            }
        }
        return base.OnGenericMotionEvent(e);
    }

    public override void OnBackPressed()
    {
        if (ConfigManager.Current.BackButtonClosesMenu)
        {
            Keyboard.BackButtonEscapeActive = true;
            Task.Delay(60).ContinueWith(_ => Keyboard.BackButtonEscapeActive = false);
            return;
        }
        base.OnBackPressed();
    }

    protected override void OnDestroy()
    {
        base.OnDestroy();
        // Cleanly tear down the isolated :game process so OpenAL audio, MonoGame GL, and SMAPI statics
        // are 100% freed for the next launch!
        FinishAndKillGameProcess();
    }

    private void FinishAndKillGameProcess()
    {
        try { Finish(); } catch { }
        Task.Delay(350).ContinueWith(_ => Android.OS.Process.KillProcess(Android.OS.Process.MyPid()));
    }
}
