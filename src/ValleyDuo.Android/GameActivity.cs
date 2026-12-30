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
        | Android.Content.PM.ConfigChanges.Density
        // Without these, changing the text size or language closes the game and loses the day.
        | Android.Content.PM.ConfigChanges.FontScale
        | Android.Content.PM.ConfigChanges.FontWeightAdjustment
        | Android.Content.PM.ConfigChanges.Locale
        | Android.Content.PM.ConfigChanges.LayoutDirection
        | Android.Content.PM.ConfigChanges.ColorMode
        | Android.Content.PM.ConfigChanges.Touchscreen)]
public class GameActivity : AndroidGameActivity
{
    public const string ExtraUseSmapi = "use_smapi";

    private FrameLayout? _rootOverlayHost;
    private View? _gameView;
    private VirtualJoypadOverlayView? _joypadOverlay;
    private FrameLayout? _loadingOverlay;
    private TextView? _loadingMessage;
    private TextView? _loadingCounts;
    private ProgressBar? _loadingSpinner;
    private int _problemsSeen;
    private int _readingProblems;
    private volatile bool _loadingHasProblems;

    private bool _launched;
    private volatile bool _resumed;
    private bool _isLoadingVisible = true;

    /// <summary>Keeps the artwork on the second screen until the dual screen mod has faded in over it.</summary>
    private LauncherSecondScreen? _artwork;

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);

        // Give the game its own thread. By default MonoGame runs every tick on Android's main thread, and SMAPI loads all
        // mods inside one of those ticks. Android then can't deliver a tap or button press, and after five seconds it
        // says the app isn't responding. MonoGame copies this when the game is created, so it has to be set first.
        RenderOnUIThread = false;

        ConfigureImmersiveDisplay();
        AppPaths.EnsureDirectories();
        FreezeLog.Start("Game");
        GameExitLog.KeepUnhandledExceptions();
        GameHoldService.Start(this);
        _controllers = new ControllerWatch(this);
        ConfigManager.Load();

        // Immediately detect built-in handheld / external controller BEFORE frame 0 so virtual controls NEVER flash!
        if (VirtualJoypadOverlayView.HasPhysicalGamepadAttached())
        {
            VirtualJoypadOverlayView.PhysicalGamepadDetected = true;
            if (!ConfigManager.Current.ControlStyleChosen)
            {
                ConfigManager.Current.ControlStyle = "ControllerOnly";
                ConfigManager.Current.ShowVirtualJoypad = false;
                ConfigManager.Current.AutoHideJoypadWithController = true;
                ConfigManager.Current.ControlStyleChosen = true;
                ConfigManager.Save();
            }
        }

        ShowArtworkUntilGameStarts();

        // Before SMAPI starts, because that is when CinderTap reads its settings.
        CinderTapSettings.Apply();

        TitleContainer.ExternalContentRoot = AppPaths.GameContent;
        AssemblyResolverHost.Install(this);

        // Mount permanent root FrameLayout ONCE so inserting MonoGame's SurfaceView later NEVER flashes!
        _rootOverlayHost = new FrameLayout(this)
        {
            Focusable = false,
            FocusableInTouchMode = false
        };
        UiKit.DisableSystemFocusWash(_rootOverlayHost);
        _rootOverlayHost.SetBackgroundColor(Android.Graphics.Color.Black);

        _loadingOverlay = BuildLoadingOverlay();
        UiKit.DisableSystemFocusWashRecursive(_loadingOverlay);
        _rootOverlayHost.AddView(_loadingOverlay, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));

        base.SetContentView(_rootOverlayHost);
        UiKit.DisableSystemFocusWashRecursive(Window?.DecorView);

        bool useSmapi = Intent?.GetBooleanExtra(ExtraUseSmapi, ConfigManager.Current.LaunchWithSmapi) ?? true;
        StartGameAsync(useSmapi);
    }

    // How the bundled mod and this app agree on the second screen. The names are also in the mod's AndroidScreen.cs.
    private const string ScreenReady = "ValleyDuo.SecondScreenReady", ScreenFadeMs = "ValleyDuo.SecondScreenFadeMs", ScreenTaken = "ValleyDuo.SecondScreenTaken";

    /// <summary>Tells the launcher's process that the artwork is up here, so it can take its own copy down.</summary>
    public const string ArtworkUp = "com.cordless.valleyduo.ARTWORK_UP";

    private void ShowArtworkUntilGameStarts()
    {
        // Later than the window opens, so the two copies overlap and the change can't be seen.
        new Handler(Looper.MainLooper!).PostDelayed(() => SendBroadcast(new Intent(ArtworkUp).SetPackage(PackageName)), 500);
        if (!ConfigManager.Current.EnableLauncherSecondScreen) return;
        _artwork = new LauncherSecondScreen(this);
        _artwork.ShowOrRefresh();
        AppDomain.CurrentDomain.SetData(ScreenFadeMs, UiMotion.Enabled ? 600 : 0);
        AppDomain.CurrentDomain.SetData(ScreenReady, new Action(() => RunOnUiThread(() =>
        {
            _artwork?.Dismiss();
            _artwork = null;
        })));
    }

    /// <summary>The title screen is up. If no mod wants the second screen, or it fails to show, the artwork goes by itself.</summary>
    private void LetGoOfArtwork()
    {
        bool taken = AppDomain.CurrentDomain.GetData(ScreenTaken) is true;
        new Handler(Looper.MainLooper!).PostDelayed(() =>
        {
            _artwork?.FadeOut();
            _artwork = null;
        }, taken ? 15000 : 350);
    }

    private ControllerWatch? _controllers;

    /// <summary>Brings the on-screen buttons back when the last controller disconnects.</summary>
    private sealed class ControllerWatch : Java.Lang.Object, Android.Hardware.Input.InputManager.IInputDeviceListener
    {
        private readonly GameActivity _activity;

        public ControllerWatch(GameActivity activity)
        {
            _activity = activity;
            (activity.GetSystemService(InputService) as Android.Hardware.Input.InputManager)?.RegisterInputDeviceListener(this, null);
        }

        public void OnInputDeviceAdded(int deviceId) { }
        public void OnInputDeviceChanged(int deviceId) { }

        public void OnInputDeviceRemoved(int deviceId)
        {
            if (!VirtualJoypadOverlayView.PhysicalGamepadDetected || VirtualJoypadOverlayView.HasPhysicalGamepadAttached()) return;
            VirtualJoypadOverlayView.PhysicalGamepadDetected = false;
            _activity._joypadOverlay?.PostInvalidate();
        }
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

    protected override void OnResume()
    {
        base.OnResume();
        _resumed = true;
        ApplyImmersiveSystemUi();
        UiKit.DisableSystemFocusWashRecursive(Window?.DecorView);
        _gameView?.RequestFocus();
    }

    protected override void OnPause()
    {
        _resumed = false;
        // The finger's "up" goes to whatever covers the game now, so don't wait for it.
        _joypadOverlay?.LetGo();
        Haptics.Stop();
        TriggerBridge.Reset();
        base.OnPause();
    }

    public override void OnWindowFocusChanged(bool hasFocus)
    {
        base.OnWindowFocusChanged(hasFocus);
        if (hasFocus)
        {
            ApplyImmersiveSystemUi();
            UiKit.DisableSystemFocusWashRecursive(Window?.DecorView);
            _gameView?.RequestFocus();
        }
        else TriggerBridge.Reset();
    }

    /// <summary>
    /// Overrides SetContentView so when SMAPI/MonoGame attaches the game SurfaceView,
    /// Valley Duo inserts it smoothly BEHIND the already-mounted loading overlay (ZERO window flash!).
    /// </summary>
    public override void SetContentView(View? view)
    {
        if (view == null || ReferenceEquals(view, _loadingOverlay) || ReferenceEquals(view, _rootOverlayHost))
        {
            base.SetContentView(view);
            return;
        }

        if (_rootOverlayHost == null)
        {
            _rootOverlayHost = new FrameLayout(this)
            {
                Focusable = false,
                FocusableInTouchMode = false
            };
            UiKit.DisableSystemFocusWash(_rootOverlayHost);
            _rootOverlayHost.SetBackgroundColor(Android.Graphics.Color.Black);
            base.SetContentView(_rootOverlayHost);
        }

        if (view.Parent is ViewGroup oldParent)
            oldParent.RemoveView(view);
        if (_gameView != null && _gameView.Parent is ViewGroup prevParent)
            prevParent.RemoveView(_gameView);

        _gameView = view;
        // CRITICAL: Disable Android's system defaultFocusHighlight on MonoGame's SurfaceView!
        UiKit.DisableSystemFocusWash(view);
        // Insert game SurfaceView at index 0 (BEHIND _loadingOverlay so there is ZERO startup flash!)
        _rootOverlayHost.AddView(view, 0, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));

        if (_joypadOverlay != null && _joypadOverlay.Parent is ViewGroup jp)
            jp.RemoveView(_joypadOverlay);

        // ALWAYS mount the touch/joypad bridge overlay (even in ControllerOnly mode!).
        // In ControllerOnly mode it draws ZERO virtual controls on screen, while keeping touchscreen taps,
        // CinderTap, Pinch-to-Zoom, Hold-to-Split, and Rearrange HUD working (see TouchBridge).
        _joypadOverlay = new VirtualJoypadOverlayView(this)
        {
            Focusable = false,
            FocusableInTouchMode = false
        };
        UiKit.DisableSystemFocusWash(_joypadOverlay);
        _rootOverlayHost.AddView(_joypadOverlay, 1, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));

        // Keep _loadingOverlay on top until GL finishes rendering initial frames
        if (_loadingOverlay != null && _isLoadingVisible)
            _loadingOverlay.BringToFront();

        UiKit.DisableSystemFocusWashRecursive(Window?.DecorView);

        // Ensure MonoGameAndroidGameView keeps hardware gamepad / Retroid Pocket Duo button focus!
        view.Focusable = true;
        view.FocusableInTouchMode = true;
        view.RequestFocus();
        ApplyImmersiveSystemUi();
    }

    private FrameLayout BuildLoadingOverlay()
    {
        var theme = ThemeService.Active;
        var root = new FrameLayout(this)
        {
            Focusable = false,
            FocusableInTouchMode = false
        };
        UiKit.DisableSystemFocusWash(root);
        root.SetBackgroundColor(Android.Graphics.Color.Black);

        // 1. Slightly blurred scraped SteamGridDB Hero background (or refined deep gradient fallback)
        var heroBmp = SteamGridDbService.LoadHeroBitmap();
        if (heroBmp != null)
        {
            var bgImg = new ImageView(this);
            bgImg.SetScaleType(ImageView.ScaleType.CenterCrop);
            bgImg.SetImageBitmap(heroBmp);
            if (Build.VERSION.SdkInt >= BuildVersionCodes.S)
            {
                try
                {
                    bgImg.SetRenderEffect(RenderEffect.CreateBlurEffect(14f, 14f, Shader.TileMode.Clamp!));
                }
                catch { }
            }
            root.AddView(bgImg, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));
        }
        else
        {
            var bgView = new View(this);
            bgView.Background = new GradientDrawable(GradientDrawable.Orientation.TlBr, new int[]
            {
                theme.Parse(theme.HeroGradientStart),
                theme.Parse(theme.Background),
                theme.Parse(theme.HeroGradientEnd)
            });
            root.AddView(bgView, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));
        }

        // 2. Subtle cinematic dark vignette so centered logo & bottom status read crisply
        var scrim = new View(this);
        scrim.Background = new GradientDrawable(GradientDrawable.Orientation.TopBottom, new int[]
        {
            Android.Graphics.Color.Argb(110, 0, 0, 0),
            Android.Graphics.Color.Argb(95, 0, 0, 0),
            Android.Graphics.Color.Argb(220, 0, 0, 0)
        });
        root.AddView(scrim, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));

        // 3. Centered Scraped Marquee Logo (cleanly sized in the middle of the screen)
        var marqueeBmp = SteamGridDbService.LoadMarqueeBitmap();
        if (marqueeBmp != null)
        {
            var logoImg = new ImageView(this);
            logoImg.SetScaleType(ImageView.ScaleType.CenterInside);
            logoImg.SetImageBitmap(marqueeBmp);
            var logoLp = new FrameLayout.LayoutParams(
                UiKit.Dp(this, 310),
                UiKit.Dp(this, 120),
                GravityFlags.Center);
            root.AddView(logoImg, logoLp);
        }
        else
        {
            var title = new TextView(this)
            {
                Text = "STARDEW VALLEY",
                TextSize = 26f,
                LetterSpacing = 0.16f,
                Gravity = GravityFlags.Center
            };
            title.SetTextColor(Android.Graphics.Color.ParseColor("#FFFBF4"));
            title.SetTypeface(Typeface.DefaultBold, TypefaceStyle.Bold);
            title.SetShadowLayer(12f, 0f, 3f, Android.Graphics.Color.Argb(190, 0, 0, 0));
            root.AddView(title, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent, GravityFlags.Center));
        }

        // 4. Clean Bottom Bar: Subtle status text bottom-left + small-but-crisp circular spinner bottom-right
        var bottomBar = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        bottomBar.SetGravity(GravityFlags.CenterVertical);

        var textCol = new LinearLayout(this) { Orientation = Orientation.Vertical };
        textCol.LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f);

        _loadingMessage = new TextView(this)
        {
            Text = "Preparing runtime...",
            TextSize = 13f
        };
        _loadingMessage.SetTextColor(Android.Graphics.Color.ParseColor("#E6F5F7FA"));
        _loadingMessage.SetSingleLine(true);
        _loadingMessage.Ellipsize = Android.Text.TextUtils.TruncateAt.End;
        textCol.AddView(_loadingMessage);

        _loadingCounts = new TextView(this)
        {
            Text = "",
            TextSize = 11f,
            Visibility = ViewStates.Gone
        };
        _loadingCounts.SetTextColor(Android.Graphics.Color.ParseColor("#A6D5DCE6"));
        _loadingCounts.SetPadding(0, UiKit.Dp(this, 2), 0, 0);
        textCol.AddView(_loadingCounts);
        bottomBar.AddView(textCol);

        _loadingSpinner = new ProgressBar(this, null, Android.Resource.Attribute.ProgressBarStyle)
        {
            Indeterminate = true
        };
        _loadingSpinner.IndeterminateTintList = Android.Content.Res.ColorStateList.ValueOf(theme.Parse(theme.Primary));
        int spinSz = UiKit.Dp(this, 34);
        var spinLp = new LinearLayout.LayoutParams(spinSz, spinSz);
        spinLp.LeftMargin = UiKit.Dp(this, 16);
        bottomBar.AddView(_loadingSpinner, spinLp);

        var barLp = new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent, GravityFlags.Bottom);
        barLp.SetMargins(UiKit.Dp(this, 28), 0, UiKit.Dp(this, 28), UiKit.Dp(this, 24));
        root.AddView(bottomBar, barLp);

        return root;
    }

    private Task UpdateLoadingOverlayAsync(string message, float progress, int errors, int warnings)
    {
        RunOnUiThread(() =>
        {
            if (_loadingMessage != null)
            {
                int pct = (int)Math.Clamp(progress * 100f, 0f, 100f);
                _loadingMessage.Text = pct > 0 && pct < 100 ? $"{message}  ({pct}%)" : message;
            }
            if (_loadingCounts != null)
            {
                // SMAPI counts every line it logs, so one skipped mod reads as five or more errors.
                // Its count only tells us when to read the log again; the log gives the real number.
                if (errors + warnings > _problemsSeen)
                {
                    _problemsSeen = errors + warnings;
                    RefreshLoadingProblems();
                }
            }

            if (progress >= 0.99f && _isLoadingVisible)
            {
                _isLoadingVisible = false;
                LetGoOfArtwork();
                var overlay = _loadingOverlay;
                if (overlay != null)
                {
                    // Wait 350ms for MonoGame's GL thread to paint its first clean frame underneath,
                    // then smoothly cross-fade out so there is ZERO startup flash!
                    // Stay a little longer when there is something to read at the bottom left.
                    overlay.Animate()
                        ?.Alpha(0f)
                        .SetStartDelay(_loadingHasProblems ? 2600 : 350)
                        .SetDuration(UiMotion.Enabled ? 280 : 0)
                        .WithEndAction(new Java.Lang.Runnable(() =>
                        {
                            try { overlay.Visibility = ViewStates.Gone; } catch { }
                        }))
                        .Start();
                }
            }
        });
        return Task.CompletedTask;
    }

    /// <summary>The launcher shows this file as a problem for as long as it is there.</summary>
    private static void ForgetLastCrash()
    {
        try
        {
            var crash = Path.Combine(AppPaths.Logs, "last-crash.txt");
            if (File.Exists(crash)) File.Move(crash, Path.Combine(AppPaths.Logs, "previous-crash.txt"), overwrite: true);
        }
        catch { }
    }

    private void RefreshLoadingProblems()
    {
        if (Interlocked.Exchange(ref _readingProblems, 1) == 1) return;
        Task.Run(async () =>
        {
            int handled;
            do
            {
                handled = Volatile.Read(ref _problemsSeen);
                await Task.Delay(200); // SMAPI writes its log from a queue, so let the newest lines land first
                ShowLoadingProblems(LogService.ReadLatestLog(1));
            } while (handled != Volatile.Read(ref _problemsSeen));
            Volatile.Write(ref _readingProblems, 0);
        });
    }

    private void ShowLoadingProblems(SmapiLogSummary log)
    {
        var text = LogExplainer.CountText(log.ErrorCount, log.WarningCount);
        if (text.Length == 0) return;
        _loadingHasProblems = true;

        RunOnUiThread(() =>
        {
            if (_loadingCounts == null) return;
            _loadingCounts.Text = $"{text}  •  See Logs for what this means";
            _loadingCounts.SetTextColor(Android.Graphics.Color.ParseColor(log.ErrorCount > 0 ? "#FFB4A9" : "#FFD591"));
            if (_loadingCounts.Visibility == ViewStates.Visible) return;
            _loadingCounts.Alpha = 0f;
            _loadingCounts.Visibility = ViewStates.Visible;
            _loadingCounts.Animate()?.Alpha(1f).SetDuration(UiMotion.Enabled ? 220 : 0).Start();
        });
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

                // SMAPI needs 1.6.14 or later. Steam's older branches and old copies would fail later with an unclear error.
                Version? gameVersion;
                try { gameVersion = AssemblyName.GetAssemblyName(Path.Combine(AppPaths.GameFiles, "Stardew Valley.dll")).Version; }
                catch (BadImageFormatException) { throw new InvalidDataException("Stardew Valley.dll is damaged."); }
                if (useSmapi && gameVersion != null && gameVersion < new Version(1, 6, 14))
                    throw new NotSupportedException($"Your game files are Stardew Valley {gameVersion.ToString(3)}, but mods need 1.6.14 or later. Download the game again from the \"public\" branch in Valley Duo's Steam settings, or copy newer game files from your PC.");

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

                // "Play without mods" uses SMAPI too, with an empty mods folder, so the game starts the same way as always.
                // SMAPI can't run older game versions, and it may be missing. Those start the game directly.
                bool smapiCanRun = AppPaths.HasValidSmapi && (gameVersion == null || gameVersion >= new Version(1, 6, 14));
                if (smapiCanRun)
                {
                    await LaunchWithSmapiAsync(useSmapi ? AppPaths.Mods : AppPaths.NoMods);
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
                    var problem = LogExplainer.ExplainCrash(fullReport);
                    UiKit.ShowModal(
                        this,
                        problem.Title,
                        null,
                        (body, _) =>
                        {
                            var msgTv = UiKit.BodyText(this, theme, $"{problem.Meaning}\n\n{problem.Fix}", 13.5f);
                            msgTv.SetTextColor(theme.Parse(theme.TextPrimary));
                            body.AddView(msgTv);

                            var details = $"{rootEx.GetType().Name}: {rootEx.Message}\n{FormatCompactDiagnostics(ex, rootEx)}";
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

    private async Task LaunchWithSmapiAsync(string modsFolder)
    {
        Directory.CreateDirectory(modsFolder);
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

            Func<string, float, int, int, Task> progressHandler = (message, progress, errors, warnings) =>
            {
                // SMAPI says this once the title screen has been drawn, so the game does start.
                if (progress >= 0.99f) Task.Run(ForgetLastCrash);
                return UpdateLoadingOverlayAsync(message, progress, errors, warnings);
            };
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
                // SMAPI calls this in the middle of a game tick, so the game must not wait for the log.
                // Read it before the title screen shows, so the fade's length can allow for any problems found.
                Task.Run(async () =>
                {
                    try
                    {
                        _ = UpdateLoadingOverlayAsync("Opening the title screen...", 0f, 0, 0);
                        await Task.Delay(150);
                        ShowLoadingProblems(LogService.ReadLatestLog(1));
                    }
                    finally
                    {
                        // SMAPI ends the loading screen when the title screen shows. If a mod changed that screen, it never does.
                        await Task.Delay(TimeSpan.FromSeconds(60));
                        _ = UpdateLoadingOverlayAsync("Ready!", 1.0f, 0, 0);
                    }
                });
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
                "mods" => modsFolder,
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
        // MonoGame draws nothing until its view is resumed and the game is marked active. Its own resume event did that
        // before the game existed, so do it again here, in the same order as SMAPI.
        SynchronizationContext? uiContext = null;
        await RunOnUiThreadAsync(() =>
        {
            uiContext = SynchronizationContext.Current;
            (gameView as MonoGameAndroidGameView)?.Resume();
        });
        var before = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(uiContext); // Run() takes it from the thread it is called on
        try { runner.Run(); }
        finally { SynchronizationContext.SetSynchronizationContext(before); }
        if (_resumed) MarkGameActive(runner);
    }

    private static void MarkGameActive(Game game)
    {
        const BindingFlags instance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        var platform = typeof(Game).GetField("Platform", instance)?.GetValue(game);
        var isActive = platform?.GetType().GetProperty("IsActive", instance)
            ?? throw new MissingMemberException("Game.Platform.IsActive not found.");
        isActive.SetValue(platform, true);
    }

    private Task RunOnUiThreadAsync(Action action)
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        RunOnUiThread(() =>
        {
            try
            {
                action();
                done.SetResult();
            }
            catch (Exception ex) { done.SetException(ex); }
        });
        return done.Task;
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
            if (_joypadOverlay.ProcessDispatchTouchEvent(e))
                return true;
        }
        return base.DispatchTouchEvent(e);
    }

    public override bool DispatchKeyEvent(KeyEvent? e)
    {
        if (e != null) TriggerBridge.OnKey(e);

        if (e != null && e.KeyCode == Keycode.Back && ConfigManager.Current.BackButtonClosesMenu)
        {
            if (e.Action == KeyEventActions.Down && e.RepeatCount == 0) PressEscape();
            return true;
        }

        // Detect physical gamepad automatically so Virtual Joypad auto-hides. The cursor needs no help here: TouchBridge
        // hands it back by itself when the controller moves it.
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

    public override bool DispatchGenericMotionEvent(MotionEvent? e)
    {
        if (e != null) TriggerBridge.OnMotion(e);
        return base.DispatchGenericMotionEvent(e);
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
        if (ConfigManager.Current.BackButtonClosesMenu) PressEscape();
        else base.OnBackPressed();
    }

    /// <summary>Android's Back becomes the Escape key: it closes the open menu, or opens the game's own menu. The key stays
    /// down for a moment, because a back swipe presses and lets go at once and the game looks only once per tick.</summary>
    private void PressEscape()
    {
        var view = _gameView;
        if (_isLoadingVisible || view == null) return;
        view.OnKeyDown(Keycode.Escape, new KeyEvent(KeyEventActions.Down, Keycode.Escape));
        view.PostDelayed(() => view.OnKeyUp(Keycode.Escape, new KeyEvent(KeyEventActions.Up, Keycode.Escape)), 80);
    }

    protected override void OnStart()
    {
        base.OnStart();
        _artwork?.ShowOrRefresh();
    }

    protected override void OnStop()
    {
        // Another app is in front, so leave it the second screen too.
        _artwork?.Dismiss();
        base.OnStop();
    }

    protected override void OnDestroy()
    {
        // End the isolated :game process so OpenAL audio, MonoGame GL and SMAPI statics are freed for the next launch.
        // First, because base.OnDestroy takes the game apart while its thread may still be running, and could get stuck.
        FinishAndKillGameProcess();
        base.OnDestroy();
    }

    private void FinishAndKillGameProcess()
    {
        GameHoldService.Stop(this);
        try { Finish(); } catch { }
        Task.Delay(350).ContinueWith(_ => Android.OS.Process.KillProcess(Android.OS.Process.MyPid()));
    }
}
