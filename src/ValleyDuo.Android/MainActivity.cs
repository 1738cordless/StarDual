using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Android;
using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Content.Res;
using Android.Graphics;
using Android.OS;
using Android.Provider;
using Android.Views;
using Android.Views.Animations;
using Android.Widget;
using AndroidX.AppCompat.App;
using AndroidX.Core.App;
using AndroidX.Core.Content;
using AndroidX.Core.View;
using ValleyDuo.Services;
using ValleyDuo.Services.Mods;
using ValleyDuo.UI;
using Orientation = Android.Widget.Orientation;
using Path = System.IO.Path;

namespace ValleyDuo;

[Activity(
    Name = "com.cordless.valleyduo.MainActivity",
    Label = "Valley Duo",
    MainLauncher = true,
    Exported = true,
    // Not SingleTask: that makes Android close the running game whenever the app icon is tapped.
    LaunchMode = LaunchMode.SingleTop,
    Theme = "@style/ValleyDuoTheme",
    ConfigurationChanges = ConfigChanges.Orientation
        | ConfigChanges.ScreenSize
        | ConfigChanges.SmallestScreenSize
        | ConfigChanges.ScreenLayout
        | ConfigChanges.Keyboard
        | ConfigChanges.KeyboardHidden
        | ConfigChanges.Navigation
        | ConfigChanges.UiMode
        | ConfigChanges.Density
        // Without these, changing the text size or language during a download loses its progress window.
        | ConfigChanges.FontScale
        | ConfigChanges.FontWeightAdjustment
        | ConfigChanges.Locale
        | ConfigChanges.LayoutDirection)]
public class MainActivity : AppCompatActivity
{
    private const int RequestStorageCode = 1001;
    private const int RequestNotificationsCode = 1003;
    private const int RequestPickModArchiveCode = 1002;

    private int _currentTab; // 0=Home, 1=Mods, 2=Dual Screen, 3=Saves&Logs, 4=Settings
    private string _returnHomeFocusKey = "home:play";
    private LinearLayout? _shellRoot;
    private FrameLayout? _contentHost;
    private ScrollView? _activeScrollView;
    private ModsView? _modsView;
    private SettingsView? _settingsView;
    private ReleaseUpdateInfo? _pendingAppUpdate;
    private FeaturedModHighlight? _featuredHighlight;
    private LauncherSecondScreen? _secondScreen;
    private Dialog? _screenOffDialog;
    private bool _bootstrapped;
    private bool _updatePopupShownThisSession;
    private int _renderedTab = -1;
    private bool _launching;
    private bool _resumed;
    private Dialog? _storagePrompt;
    private bool _askedForStorage;

    // Left stick and D-pad navigation
    private readonly UiKit.StickNavigator _stickNav;

    public MainActivity() => _stickNav = new UiKit.StickNavigator(() => HasWindowFocus);

    private string CurrentTabName => _currentTab switch
    {
        0 => "Home",
        1 => "Mods",
        2 => "Dual Screen",
        3 => SavesAndLogsView.ShowingLogs ? "Game log" : "Saves",
        4 => "Settings",
        _ => "Home"
    };

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);

        // Some home screens open a second launcher on top of the running game. Step aside, so the icon goes back to the game.
        if (!IsTaskRoot && Intent?.Action == Intent.ActionMain && Intent.HasCategory(Intent.CategoryLauncher))
        {
            Finish();
            return;
        }

        FreezeLog.Start("Launcher");
        KeepAliveService.AppOpened();
        ConfigManager.Load();
        ApplyImmersiveFullscreen();
        _secondScreen = new LauncherSecondScreen(this);
        RebuildShellUi(preserveState: false);

        if (!HasStoragePermission())
        {
            PromptStoragePermission();
        }
        else
        {
            BootstrapOnStartupAsync();
        }
        if (savedInstanceState == null) ContinueNexusDownload(Intent);
    }

    protected override void OnNewIntent(Intent? intent)
    {
        base.OnNewIntent(intent);
        ContinueNexusDownload(intent);
    }

    /// <summary>The Nexus website opens nxm:// links with this app when "Mod manager download" is pressed.</summary>
    private void ContinueNexusDownload(Intent? intent)
    {
        if (intent?.Action != Intent.ActionView || NexusCatalog.ParseNxmLink(intent.DataString) is not { } link) return;
        intent.SetData(null);
        if (_currentTab != 1) NavigateToTab(1);
        _ = ModDownloads.ContinueFromWebsiteAsync(this, link);
    }

    public void ModDownloadChanged() => RunOnUiThread(() => _modsView?.DownloadChanged());

    protected override void OnResume()
    {
        base.OnResume();
        _resumed = true;
        ComeBackFromGame();
        ApplyImmersiveFullscreen();
        if (HasStoragePermission() && ConfigManager.ReloadIfChangedByGame())
            RebuildShellUi(preserveState: true);
        ApplyKeepRunningState();
        if (HasStoragePermission() && !_bootstrapped)
            BootstrapOnStartupAsync();
        // Came back without allowing it. Nothing works without storage, so ask again.
        if (HasStoragePermission()) _storagePrompt?.Dismiss();
        else PromptStoragePermission();
        // The farm, mods and log can all be different after playing.
        if (_currentTab == 0 && HasStoragePermission())
            HomeSnapshot.Refresh(OnHomeSnapshotChanged);
        RefreshLauncherSecondScreen();
    }

    protected override void OnPause()
    {
        base.OnPause();
        _resumed = false;
        // On the way into the game the artwork stays until the game shows its own copy of it.
        if (_screenOffDialog == null && !_launching)
            _secondScreen?.Dismiss();
    }

    /// <summary>The game says its own copy of the artwork is on the second screen, so this one can go.</summary>
    private sealed class ArtworkHandover : BroadcastReceiver
    {
        private readonly MainActivity _activity;
        public ArtworkHandover(MainActivity activity) => _activity = activity;
        public override void OnReceive(Context? context, Intent? intent) => _activity.LetGoOfSecondScreen();
    }

    private ArtworkHandover? _artworkHandover;

    private void LetGoOfSecondScreen()
    {
        if (!_resumed && _screenOffDialog == null) _secondScreen?.Dismiss();
    }

    private void ListenForArtworkHandover()
    {
        if (_artworkHandover != null) return;
        _artworkHandover = new ArtworkHandover(this);
        var filter = new IntentFilter(GameActivity.ArtworkUp);
        if (OperatingSystem.IsAndroidVersionAtLeast(33)) RegisterReceiver(_artworkHandover, filter, ReceiverFlags.NotExported);
        else RegisterReceiver(_artworkHandover, filter);
    }

    protected override void OnDestroy()
    {
        ExitScreenOffMode();
        _secondScreen?.Dismiss();
        if (_artworkHandover != null) UnregisterReceiver(_artworkHandover);
        base.OnDestroy();
    }

    /// <summary>Android 13 and later hide the "still running" and download notifications until the player allows them.
    /// Everything works without them too, so the answer doesn't matter here.</summary>
    public void AskForNotifications()
    {
        if (OperatingSystem.IsAndroidVersionAtLeast(33) && CheckSelfPermission(Manifest.Permission.PostNotifications) != Permission.Granted)
            RequestPermissions(new[] { Manifest.Permission.PostNotifications }, RequestNotificationsCode);
    }

    public void ApplyKeepRunningState()
    {
        try
        {
            if (ConfigManager.Current.KeepAppRunning && _screenOffDialog == null)
                Window?.AddFlags(WindowManagerFlags.KeepScreenOn);
            else if (_screenOffDialog == null)
                Window?.ClearFlags(WindowManagerFlags.KeepScreenOn);

            KeepAliveService.SyncWithConfig(this);
        }
        catch { }
    }

    /// <summary>
    /// Dual-OLED Screen-Off Mode: turns BOTH Display 1 & Display 2 100% pure #000000 black at minimum
    /// brightness while keeping CPU, Wi-Fi, downloads, and tasks running at full speed!
    /// Double-tap or press B / Back to wake both screens cleanly.
    /// </summary>
    public void EnterScreenOffMode()
    {
        if (_screenOffDialog != null && _screenOffDialog.IsShowing) return;

        // Hold foreground WakeLock + WifiLock so Android 16 never sleeps downloads while screens are blacked out
        KeepAliveService.AcquireDownloadHold(this, "Screens off — Valley Duo task running");
        _secondScreen?.SetBlackout(true);

        var dlg = new Dialog(this, Android.Resource.Style.ThemeTranslucentNoTitleBarFullScreen);
        dlg.RequestWindowFeature((int)WindowFeatures.NoTitle);
        dlg.SetCancelable(true);
        dlg.SetCanceledOnTouchOutside(false);

        var black = new FrameLayout(this) { Clickable = true, Focusable = true };
        black.SetBackgroundColor(Color.Black);

        var hint = new TextView(this)
        {
            Text = "Both screens off — task keeps running\nDouble-tap or press B to wake",
            TextSize = 13f,
            Gravity = GravityFlags.Center
        };
        hint.SetTextColor(Color.Argb(150, 220, 215, 205));
        black.AddView(hint, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent, GravityFlags.Center));

        long lastTapMs = 0;
        black.Click += (_, _) =>
        {
            long now = SystemClock.UptimeMillis();
            if (now - lastTapMs <= 420)
            {
                ExitScreenOffMode();
            }
            else
            {
                lastTapMs = now;
                hint.Alpha = 0.7f;
                hint.Animate()?.Alpha(0f).SetStartDelay(1400).SetDuration(500).Start();
            }
        };

        dlg.KeyPress += (_, e) =>
        {
            if (e.Event?.Action == KeyEventActions.Down &&
                e.KeyCode is Keycode.Back or Keycode.ButtonB or Keycode.ButtonStart or Keycode.ButtonA)
            {
                e.Handled = true;
                ExitScreenOffMode();
            }
        };

        dlg.DismissEvent += (_, _) => ExitScreenOffMode();

        dlg.SetContentView(black);
        _screenOffDialog = dlg;
        dlg.Show();

        if (dlg.Window != null)
        {
            dlg.Window.SetBackgroundDrawable(new Android.Graphics.Drawables.ColorDrawable(Color.Black));
            dlg.Window.SetLayout(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent);
            dlg.Window.AddFlags(WindowManagerFlags.KeepScreenOn);
            var lp = dlg.Window.Attributes;
            if (lp != null)
            {
                lp.ScreenBrightness = 0.004f;
                dlg.Window.Attributes = lp;
            }
            if (Build.VERSION.SdkInt >= BuildVersionCodes.R)
            {
                dlg.Window.SetDecorFitsSystemWindows(false);
                dlg.Window.InsetsController?.Hide(WindowInsets.Type.StatusBars() | WindowInsets.Type.NavigationBars());
            }
        }

        // Fade whisper text to 100% pure #000000 black after 2.2s so ZERO OLED pixels stay lit!
        hint.Animate()?.Alpha(0f).SetStartDelay(2200).SetDuration(600).Start();
    }

    public void ExitScreenOffMode()
    {
        var dlg = _screenOffDialog;
        _screenOffDialog = null;
        if (dlg != null)
        {
            try { if (dlg.IsShowing) dlg.Dismiss(); } catch { }
            KeepAliveService.ReleaseDownloadHold(this);
        }
        _secondScreen?.SetBlackout(false);
        ApplyKeepRunningState();
        ApplyImmersiveFullscreen();
    }

    public override void OnWindowFocusChanged(bool hasFocus)
    {
        base.OnWindowFocusChanged(hasFocus);
        if (hasFocus) ApplyImmersiveFullscreen();
    }

    public override void OnConfigurationChanged(Configuration newConfig)
    {
        base.OnConfigurationChanged(newConfig);
        RebuildShellUi(preserveState: true);
    }

    public override void OnBackPressed()
    {
        if (_modsView?.HandleBack() == true) return;
        if (_currentTab != 0)
        {
            NavigateBackToHome();
            return;
        }
        base.OnBackPressed();
    }

    // ==================== Precision Handheld D-Pad & Analog Joystick Navigation ====================

    public override bool DispatchKeyEvent(KeyEvent? e)
    {
        if (e != null && UiKit.IsHeldPress(e)) return true;
        if (e != null && e.Action == KeyEventActions.Down)
        {
            // B button returns cleanly to Home from any sub-page
            if (e.KeyCode == Keycode.ButtonB && _currentTab != 0)
            {
                if (_modsView?.HandleBack() != true) NavigateBackToHome();
                return true;
            }

            // A / Center reliably triggers the focused console button/tile even after touch input
            if (e.KeyCode is Keycode.ButtonA or Keycode.DpadCenter or Keycode.Enter)
            {
                var cur = CurrentFocus;
                if (cur != null && cur is not EditText && cur.Clickable)
                {
                    UiMotion.ClickWithPress(cur);
                    return true;
                }
            }

            // L1 / R1 quick sub-tab switching on Mods & Saves pages
            if (e.KeyCode is Keycode.ButtonL1 or Keycode.ButtonR1)
            {
                if (_currentTab == 1)
                {
                    _modsView?.HandleShoulder(right: e.KeyCode == Keycode.ButtonR1);
                    return true;
                }
                if (_settingsView != null)
                {
                    _settingsView.HandleShoulder(right: e.KeyCode == Keycode.ButtonR1);
                    return true;
                }
                if (_currentTab == 3)
                {
                    SavesAndLogsView.ShowingLogs = !SavesAndLogsView.ShowingLogs;
                    RefreshCurrentTab(preserveState: false);
                    return true;
                }
            }

            // Precision 2D spatial D-pad movement (no diagonal misfires, no double-steps!)
            if (e.KeyCode is Keycode.DpadUp or Keycode.DpadDown or Keycode.DpadLeft or Keycode.DpadRight)
            {
                var dir = e.KeyCode switch
                {
                    Keycode.DpadUp => FocusSearchDirection.Up,
                    Keycode.DpadDown => FocusSearchDirection.Down,
                    Keycode.DpadLeft => FocusSearchDirection.Left,
                    _ => FocusSearchDirection.Right
                };
                if (MoveFocusCleanly(dir))
                    return true;
            }
        }
        else if (e != null && e.Action == KeyEventActions.Up)
        {
            // Consume key-up for D-pad & B so Android doesn't run a second focus pass
            if (e.KeyCode is Keycode.DpadUp or Keycode.DpadDown or Keycode.DpadLeft or Keycode.DpadRight)
                return true;
            if (e.KeyCode == Keycode.ButtonB && _currentTab != 0)
                return true;
        }
        return base.DispatchKeyEvent(e);
    }

    public override bool DispatchGenericMotionEvent(MotionEvent? e)
    {
        if (e != null && _stickNav.Process(e, dir => { if (!UiKit.NudgeSlider(CurrentFocus, dir)) MoveFocusCleanly(dir); }))
            return true;
        return base.DispatchGenericMotionEvent(e);
    }

    private bool MoveFocusCleanly(FocusSearchDirection dir)
    {
        if (_modsView != null) return _modsView.Move(dir);
        if (_settingsView != null) return _settingsView.Move(dir);
        var root = Window?.DecorView;
        var cur = CurrentFocus;
        if (cur == null)
        {
            var fallback = UiKit.FindViewByFocusKey(_contentHost, _currentTab == 0 ? "home:play" : null)
                ?? FindFirstFocusable(_contentHost);
            if (fallback != null)
            {
                UiKit.FocusAndScrollIntoView(fallback, _activeScrollView);
                return true;
            }
        }
        if (!UiKit.MoveFocusSpatial(root, cur, dir, _activeScrollView)) return false;
        // Going up from the second page lands on Play, not on "Play without mods" because that happens to be closer.
        if (dir == FocusSearchDirection.Up && UiKit.GetFocusKey(cur)?.StartsWith("hub:") == true
            && UiKit.GetFocusKey(CurrentFocus) == "home:vanilla" && UiKit.FindViewByFocusKey(_contentHost, "home:play") is { } play)
            UiKit.FocusAndScrollIntoView(play, _activeScrollView);
        return true;
    }

    private void EnsureViewVisibleWithMargin(View target)
    {
        if (_activeScrollView == null) return;
        target.Post(() =>
        {
            try
            {
                int margin = UiKit.Dp(this, 28);
                var rect = new Rect(-margin, -margin, target.Width + margin, target.Height + margin);
                target.RequestRectangleOnScreen(rect, false);
            }
            catch { }
        });
    }

    private static View? FindFirstFocusable(View? root)
    {
        if (root == null || root.Visibility != ViewStates.Visible) return null;
        if (root.Focusable && root.Clickable) return root;
        if (root is ViewGroup vg)
        {
            for (int i = 0; i < vg.ChildCount; i++)
            {
                var found = FindFirstFocusable(vg.GetChildAt(i));
                if (found != null) return found;
            }
        }
        return null;
    }

    // ==================== Exclusive Fullscreen & Dual-Screen Companion ====================

    public void ApplyImmersiveFullscreen()
    {
        try
        {
            if (Window == null) return;
            WindowCompat.SetDecorFitsSystemWindows(Window, false);
            Window.SetStatusBarColor(Color.Transparent);
            Window.SetNavigationBarColor(Color.Transparent);

            if (Build.VERSION.SdkInt >= BuildVersionCodes.P)
            {
                var lp = Window.Attributes;
                if (lp != null)
                {
                    lp.LayoutInDisplayCutoutMode = ConfigManager.Current.EnableFullscreenCutout
                        ? LayoutInDisplayCutoutMode.ShortEdges
                        : LayoutInDisplayCutoutMode.Default;
                    Window.Attributes = lp;
                }
            }

            if (Build.VERSION.SdkInt >= BuildVersionCodes.R)
            {
                var ctrl = Window.InsetsController;
                if (ctrl != null)
                {
                    ctrl.Hide(WindowInsets.Type.StatusBars() | WindowInsets.Type.NavigationBars());
                    ctrl.SystemBarsBehavior = (int)WindowInsetsControllerBehavior.ShowTransientBarsBySwipe;
                }
            }
            else
            {
#pragma warning disable CA1422
                var uiOpts = (StatusBarVisibility)(
                    SystemUiFlags.LayoutStable | SystemUiFlags.LayoutHideNavigation |
                    SystemUiFlags.LayoutFullscreen | SystemUiFlags.HideNavigation |
                    SystemUiFlags.Fullscreen | SystemUiFlags.ImmersiveSticky);
                Window.DecorView.SystemUiVisibility = uiOpts;
#pragma warning restore CA1422
            }
        }
        catch { }
    }

    public void RefreshLauncherSecondScreen()
    {
        // Something that finishes in the background must not cover the second screen of the game or another app.
        if (!_resumed && _screenOffDialog == null) return;
        _secondScreen?.ShowOrRefresh();
    }

    private async void BootstrapOnStartupAsync()
    {
        if (_bootstrapped) return;
        _bootstrapped = true;

        try
        {
            AppPaths.EnsureDirectories();
            ThemeService.EnsureDefaultThemesExtracted();
            await Task.Run(ModManagerService.CleanUpInterruptedInstalls);

            bool modOutdated = !SetupService.IsBundledModUpToDateOnDisk();
            if (!AppPaths.HasValidSmapi || !AppPaths.HasBundledValleyDuoMod || !AppPaths.HasEssentialPack || modOutdated || SetupService.HasUnfinishedInstall || !SetupService.IsRuntimeCurrent(this))
            {
                // Run silently on startup (no spammy bottom Android Toast popups!)
                var prog = new Progress<string>(msg => Android.Util.Log.Info("ValleyDuo.Setup", msg));
                await SetupService.EnsureCoreRuntimeExtractedAsync(this, prog);
                RefreshCurrentTab(preserveState: true);
            }

            _ = Task.Run(async () =>
            {
                _featuredHighlight = await ModManagerService.FetchFeaturedHighlightAsync();
                RunOnUiThread(() => { if (_currentTab == 0) RefreshCurrentTab(preserveState: true); });
            });

            if (ConfigManager.Current.CheckAppUpdatesOnLaunch)
            {
                _ = Task.Run(async () =>
                {
                    ReleaseUpdateInfo upd;
                    try { upd = await AppUpdaterService.CheckAppUpdateAsync(this, ConfigManager.Current.IncludePrereleaseUpdates); }
                    catch (Exception ex) { Android.Util.Log.Info("ValleyDuo.Update", $"Update check skipped: {ex.Message}"); return; }
                    if (upd.IsUpdateAvailable)
                    {
                        _pendingAppUpdate = upd;
                        RunOnUiThread(() =>
                        {
                            OnHomeSnapshotChanged();
                            if (!_updatePopupShownThisSession && !IsFinishing && !IsDestroyed)
                            {
                                _updatePopupShownThisSession = true;
                                PromptAndInstallAppUpdate(upd);
                            }
                        });
                    }
                });
            }
        }
        catch (Exception ex)
        {
            Android.Util.Log.Warn("ValleyDuo.Setup", $"Bootstrap warning: {ex}");
        }
    }

    // ==================== Full-Width No-Sidebar Console Shell ====================

    /// <summary>
    /// Updates or initializes the full-width console shell in-place (ZERO SetContentView teardown flash!).
    /// When preserveState=true, restores exact ScrollY & FocusKey BEFORE the very first frame draws
    /// via a one-shot OnPreDrawListener so switching themes is instantaneous with ZERO flash or jump!
    /// </summary>
    public void RebuildShellUi(bool preserveState = true, string? explicitFocusKey = null)
    {
        int savedScrollY = preserveState ? (_activeScrollView?.ScrollY ?? 0) : 0;
        string? savedFocusKey = explicitFocusKey ?? (preserveState ? UiKit.GetFocusKey(CurrentFocus) : null);

        var theme = ThemeService.Active;
        ApplyImmersiveFullscreen();

        if (Window != null)
        {
            var insetsCtrl = WindowCompat.GetInsetsController(Window, Window.DecorView);
            if (insetsCtrl != null)
            {
                insetsCtrl.AppearanceLightStatusBars = !theme.IsDark;
                insetsCtrl.AppearanceLightNavigationBars = !theme.IsDark;
            }
        }

        if (_shellRoot == null || _contentHost == null)
        {
            _shellRoot = new LinearLayout(this)
            {
                Orientation = Orientation.Vertical,
                Focusable = false,
                FocusableInTouchMode = false
            };
            _shellRoot.SetClipChildren(true);
            _shellRoot.SetClipToPadding(true);
            UiKit.DisableSystemFocusWash(_shellRoot);
            ViewCompat.SetOnApplyWindowInsetsListener(_shellRoot, new CutoutOnlyInsetsListener());

            _contentHost = new FrameLayout(this)
            {
                Focusable = false,
                FocusableInTouchMode = false
            };
            _contentHost.SetClipChildren(true);
            _contentHost.SetClipToPadding(true);
            UiKit.DisableSystemFocusWash(_contentHost);
            _contentHost.LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, 0, 1f);
            _shellRoot.AddView(_contentHost);

            SetContentView(_shellRoot);
            UiKit.DisableSystemFocusWashRecursive(Window?.DecorView);
            ViewCompat.RequestApplyInsets(_shellRoot);
        }

        _shellRoot.SetBackgroundColor(theme.Parse(theme.Background));

        RenderCurrentTabInternal(preserveState, savedScrollY, savedFocusKey);
        RefreshLauncherSecondScreen();
    }

    private LinearLayout BuildSubPageTopBar(ValleyTheme theme)
    {
        var bar = new LinearLayout(this)
        {
            Orientation = Orientation.Horizontal,
            Focusable = false,
            FocusableInTouchMode = false
        };
        UiKit.DisableSystemFocusWash(bar);
        bar.SetClipChildren(false);
        bar.SetClipToPadding(false);
        bar.SetGravity(GravityFlags.CenterVertical);
        bar.SetPadding(0, UiKit.Dp(this, 2), 0, UiKit.Dp(this, 14));

        var backBtn = UiKit.IconChipButton(this, theme, UiIconKind.Back, "Home", NavigateBackToHome, focusKey: "nav:back");
        bar.AddView(backBtn);

        var title = UiKit.TitleText(this, theme, CurrentTabName, 18f);
        title.SetPadding(UiKit.Dp(this, 14), 0, 0, 0);
        title.LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f);
        bar.AddView(title);

        return bar;
    }

    private sealed class CutoutOnlyInsetsListener : Java.Lang.Object, IOnApplyWindowInsetsListener
    {
        public WindowInsetsCompat OnApplyWindowInsets(View v, WindowInsetsCompat insets)
        {
            var cutout = insets.GetInsets(WindowInsetsCompat.Type.DisplayCutout());
            if (cutout != null)
                v.SetPadding(cutout.Left, cutout.Top, cutout.Right, cutout.Bottom);
            return insets;
        }
    }

    public void NavigateToTab(int tabIndex, bool openLogsSubTab = false, string? returnFocusKey = null)
    {
        if (_currentTab == 0)
        {
            _returnHomeFocusKey = returnFocusKey ?? UiKit.GetFocusKey(CurrentFocus) ?? tabIndex switch
            {
                1 => "hub:mods",
                2 => "hub:dual",
                3 => openLogsSubTab ? "hub:logs" : "hub:saves",
                4 => "hub:settings",
                _ => "home:play"
            };
        }
        _currentTab = tabIndex;
        if (tabIndex == 3) SavesAndLogsView.ShowingLogs = openLogsSubTab;
        RebuildShellUi(preserveState: false);
    }

    public void NavigateBackToHome()
    {
        _currentTab = 0;
        RebuildShellUi(preserveState: false, explicitFocusKey: _returnHomeFocusKey);
    }

    public void OnHomeSnapshotChanged()
    {
        if (_currentTab == 0 && !IsFinishing && !IsDestroyed) RefreshCurrentTab(preserveState: true);
    }

    public void RefreshCurrentTab(bool preserveState = true, string? explicitFocusKey = null)
    {
        if (_contentHost == null) return;
        int savedScrollY = preserveState ? (_activeScrollView?.ScrollY ?? 0) : 0;
        string? savedFocusKey = explicitFocusKey ?? (preserveState ? UiKit.GetFocusKey(CurrentFocus) : null);
        RenderCurrentTabInternal(preserveState, savedScrollY, savedFocusKey);
        RefreshLauncherSecondScreen();
    }

    private void RenderCurrentTabInternal(bool preserveState, int savedScrollY, string? savedFocusKey)
    {
        if (_contentHost == null) return;
        var theme = ThemeService.Active;
        if (_currentTab == 1 && preserveState && _modsView != null && ReferenceEquals(_modsView.Theme, theme))
        {
            // The mods page updates itself in place, so its scroll position and pictures stay put.
            _modsView.Reload();
            return;
        }
        _modsView = null;
        _settingsView = null;

        bool prevSuppress = UiKit.SuppressEntranceAnimations;
        UiKit.SuppressEntranceAnimations = preserveState;
        View screen;
        try
        {
            screen = _currentTab switch
            {
                0 => HomeView.Build(this, theme, _pendingAppUpdate, _featuredHighlight),
                1 => _modsView = new ModsView(this, theme),
                2 => ValleyDuoHubView.Build(this, theme),
                3 => SavesAndLogsView.Build(this, theme),
                4 => _settingsView = new SettingsView(this, theme),
                _ => HomeView.Build(this, theme, _pendingAppUpdate, _featuredHighlight)
            };
        }
        finally
        {
            UiKit.SuppressEntranceAnimations = prevSuppress;
        }

        _activeScrollView = _settingsView?.Pane ?? screen as ScrollView ?? (screen as HomeView.Page)?.Scroll;
        // Inject sub-page header INSIDE the top of the ScrollView so it scrolls naturally in place
        // (never stays pinned/stuck behind cards when scrolling down!)
        if (_currentTab != 0 && _settingsView == null && _activeScrollView?.GetChildAt(0) is LinearLayout scrollContent)
        {
            scrollContent.AddView(BuildSubPageTopBar(theme), 0);
        }
        var move = preserveState || _renderedTab < 0 || _renderedTab == _currentTab ? PageMove.None
            : _currentTab == 0 ? PageMove.Back : PageMove.Forward;
        _renderedTab = _currentTab;
        UiMotion.SwapPage(_contentHost, screen, move);

        if (_modsView != null) return; // It looks after its own focus and scrolling.

        // Restore exact ScrollY & FocusKey BEFORE the first frame paints (ZERO flash or jump!)
        var scrollRef = _activeScrollView;
        var hostRef = _contentHost;
        var decorRef = Window?.DecorView;

        if (preserveState && scrollRef != null)
        {
            scrollRef.ViewTreeObserver?.AddOnPreDrawListener(
                new PreDrawScrollAndFocusRestorer(scrollRef, decorRef, savedScrollY, savedFocusKey));
        }
        else
        {
            screen.Post(() =>
            {
                try
                {
                    if (!string.IsNullOrEmpty(savedFocusKey))
                    {
                        var target = UiKit.FindViewByFocusKey(decorRef, savedFocusKey);
                        if (target != null)
                        {
                            UiKit.FocusAndScrollIntoView(target, scrollRef);
                            return;
                        }
                    }

                    var initial = UiKit.FindViewByFocusKey(hostRef, _currentTab switch { 0 => "home:play", 4 => SettingsView.OpenSectionKey, _ => null })
                        ?? FindFirstFocusable(hostRef);
                    if (initial != null)
                        UiKit.FocusAndScrollIntoView(initial, scrollRef);
                }
                catch { }
            });
        }
    }

    /// <summary>
    /// One-shot PreDraw hook that snaps ScrollY and restores FocusKey BEFORE Android draws frame 1,
    /// completely eliminating the 1-frame flash/jump at y=0 when switching themes or toggling options.
    /// </summary>
    private sealed class PreDrawScrollAndFocusRestorer : Java.Lang.Object, ViewTreeObserver.IOnPreDrawListener
    {
        private readonly ScrollView _scroll;
        private readonly View? _decor;
        private readonly int _targetY;
        private readonly string? _focusKey;

        public PreDrawScrollAndFocusRestorer(ScrollView scroll, View? decor, int targetY, string? focusKey)
        {
            _scroll = scroll;
            _decor = decor;
            _targetY = targetY;
            _focusKey = focusKey;
        }

        public bool OnPreDraw()
        {
            try
            {
                _scroll.ViewTreeObserver?.RemoveOnPreDrawListener(this);

                if (!string.IsNullOrEmpty(_focusKey))
                {
                    var target = UiKit.FindViewByFocusKey(_decor, _focusKey);
                    if (target != null)
                        UiKit.FocusAndScrollIntoView(target, null);
                }

                if (_targetY > 0)
                    _scroll.ScrollTo(0, _targetY);
            }
            catch { }

            // Return true so this frame draws immediately with exact ScrollY & focus already applied!
            return true;
        }
    }

    // ==================== Launching Stardew Valley ====================

    public void LaunchGame(bool useSmapi)
    {
        if (!HasStoragePermission())
        {
            PromptStoragePermission();
            return;
        }
        if (!AppPaths.HasValidGameFiles)
        {
            OpenSetupWizard();
            return;
        }
        if (SetupService.IsExtracting)
        {
            ShowToast("Still finishing the update. Try again in a few seconds.");
            return;
        }
        if (ModDownloads.IsBusy)
        {
            ShowToast("A mod is still installing. Try again when it's done.");
            return;
        }
        if (useSmapi && !AppPaths.HasValidSmapi)
        {
            RunCoreExtraction(force: true);
            return;
        }

        // Auto-apply Cinderbox default controller mode immediately on handhelds / controllers (never ask!)
        if (!ConfigManager.Current.ControlStyleChosen)
        {
            if (ValleyDuo.GameHost.VirtualJoypadOverlayView.HasPhysicalGamepadAttached())
            {
                ConfigManager.Current.ControlStyle = "ControllerOnly";
                ConfigManager.Current.ShowVirtualJoypad = false;
                ConfigManager.Current.AutoHideJoypadWithController = true;
                ConfigManager.Current.ControlStyleChosen = true;
                ConfigManager.Save();
            }
            else
            {
                PromptFirstLaunchControlStyle(useSmapi);
                return;
            }
        }

        LaunchGameNow(useSmapi);
    }

    private void PromptFirstLaunchControlStyle(bool useSmapi)
    {
        void Pick(string style, bool showJoypad)
        {
            ConfigManager.Current.ControlStyle = style;
            ConfigManager.Current.ShowVirtualJoypad = showJoypad;
            ConfigManager.Current.ControlStyleChosen = true;
            ConfigManager.Save();
            LaunchGameNow(useSmapi);
        }

        var opts = new[]
        {
            new ActionMenuOption(
                "Controller + Touch (Recommended for Handhelds)",
                "Clean fullscreen with zero on-screen joypad — full gamepad support plus tap-to-interact & HUD drag anytime",
                () => Pick("ControllerOnly", false),
                Highlight: true,
                Icon: UiIconKind.Gamepad),
            new ActionMenuOption(
                "Tap to Move (CinderTap)",
                "Direct touchscreen tap-to-walk and tap-to-interact",
                () => Pick("TapToMove", false),
                Icon: UiIconKind.Play),
            new ActionMenuOption(
                "Hybrid (Tap + Virtual Joypad)",
                "Touch interaction alongside an on-screen analog stick & buttons",
                () => Pick("Hybrid", true),
                Icon: UiIconKind.DualScreen),
            new ActionMenuOption(
                "Virtual Joypad",
                "Full on-screen virtual stick and A/B/X/Y touch buttons",
                () => Pick("VirtualJoypad", true),
                Icon: UiIconKind.Gamepad)
        };

        UiKit.ShowActionMenu(
            this,
            "Choose Your Control Style",
            "You can change this anytime later in Settings → Controls",
            opts);
    }

    private void LaunchGameNow(bool useSmapi)
    {
        ConfigManager.Current.LaunchWithSmapi = useSmapi;
        ConfigManager.Save();

        var intent = new Intent(this, typeof(GameActivity));
        intent.PutExtra(GameActivity.ExtraUseSmapi, useSmapi);

        if (_launching) return;
        _launching = true;
        ListenForArtworkHandover();
        // The game answers within a few seconds. If it never does, don't leave the artwork over whatever came instead.
        new Handler(Looper.MainLooper!).PostDelayed(LetGoOfSecondScreen, 20000);
        if (_shellRoot == null || !UiMotion.Enabled)
        {
            StartActivity(intent);
            return;
        }
        // Fade to the black that the game's loading screen starts with, so the two run into each other.
        _shellRoot.Animate()?.Alpha(0f).SetDuration(200).Start();
        _shellRoot.PostDelayed(() => StartActivity(intent), 200);
    }

    private void ComeBackFromGame()
    {
        if (!_launching) return;
        _launching = false;
        _shellRoot?.Animate()?.Alpha(1f).SetDuration(260).Start();
    }

    // ==================== Built-in SteamGridDB Artwork Scraper Modal ====================

    public void OpenSteamGridDbModal()
    {
        var theme = ThemeService.Active;
        string activeKind = "heroes";
        LinearLayout? gridHost = null;
        TextView? statusTv = null;
        Button? heroTabBtn = null;
        Button? logoTabBtn = null;
        EditText? tokenEt = null;
        CancellationTokenSource? loadCts = null;

        async Task LoadArtworkGridAsync(string kind)
        {
            activeKind = kind;
            loadCts?.Cancel();
            loadCts = new CancellationTokenSource();
            var ct = loadCts.Token;

            string key = (tokenEt?.Text ?? ApiKeyStore.SteamGridDb).Trim();
            if (string.IsNullOrWhiteSpace(key))
            {
                if (statusTv != null) statusTv.Text = "Enter and save your free SteamGridDB API token above to browse Hero Backgrounds and Marquees.";
                gridHost?.RemoveAllViews();
                return;
            }

            if (statusTv != null) statusTv.Text = kind == "heroes" ? "Fetching Stardew Valley Hero Backgrounds..." : "Fetching Stardew Valley Marquee Logos...";
            gridHost?.RemoveAllViews();

            try
            {
                var items = kind == "heroes"
                    ? await SteamGridDbService.FetchHeroesAsync(key, ct)
                    : await SteamGridDbService.FetchMarqueesAsync(key, ct);
                if (ct.IsCancellationRequested || gridHost == null) return;

                if (items.Count == 0)
                {
                    if (statusTv != null) statusTv.Text = "No artwork returned by SteamGridDB.";
                    return;
                }

                if (statusTv != null)
                    statusTv.Text = $"Showing {items.Count} {(kind == "heroes" ? "Hero Backgrounds" : "Marquee Logos")} — tap any tile to apply immediately.";

                for (int i = 0; i < items.Count; i += 2)
                {
                    var row = UiKit.GridRow(this, bottomMarginDp: 4);
                    for (int c = 0; c < 2; c++)
                    {
                        int idx = i + c;
                        if (idx >= items.Count)
                        {
                            var sp = new View(this);
                            sp.LayoutParameters = new LinearLayout.LayoutParams(0, 1, 1f);
                            row.AddView(sp);
                            continue;
                        }

                        var item = items[idx];
                        var tile = new LinearLayout(this) { Orientation = Orientation.Vertical };
                        int tp = UiKit.Dp(this, 8);
                        tile.SetPadding(tp, tp, tp, tp);
                        UiKit.AttachInteractiveLift(tile, theme, elevatedSurface: true);
                        var tLp = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f);
                        if (c == 0) tLp.RightMargin = UiKit.Dp(this, 10);
                        tile.LayoutParameters = tLp;

                        var imgFrame = new FrameLayout(this) { ClipToOutline = true };
                        imgFrame.Background = UiKit.RoundedBox(Color.ParseColor("#0B0C10"), UiKit.Dp(this, 8));
                        var img = new ImageView(this);
                        img.SetScaleType(kind == "heroes" ? ImageView.ScaleType.CenterCrop : ImageView.ScaleType.CenterInside);
                        if (kind == "logos") img.SetPadding(UiKit.Dp(this, 10), UiKit.Dp(this, 10), UiKit.Dp(this, 10), UiKit.Dp(this, 10));
                        imgFrame.AddView(img, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, UiKit.Dp(this, 92)));
                        tile.AddView(imgFrame, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, UiKit.Dp(this, 92)));

                        var meta = UiKit.BodyText(this, theme,
                            $"{item.Width}×{item.Height}" + (string.IsNullOrEmpty(item.Author) ? "" : $"  •  {item.Author}"),
                            10.5f, muted: true);
                        meta.SetSingleLine(true);
                        meta.SetPadding(0, UiKit.Dp(this, 6), 0, 0);
                        tile.AddView(meta);

                        tile.Click += async (_, _) =>
                        {
                            var (pDlg, _, _, _) = UiKit.ShowProgressModal(this, "Saving Artwork", kind == "heroes" ? "Downloading Hero Background..." : "Downloading Marquee Logo...");
                            try
                            {
                                if (kind == "heroes")
                                    await SteamGridDbService.SaveHeroFromUrlAsync(item.Url);
                                else
                                    await SteamGridDbService.SaveMarqueeFromUrlAsync(item.Url);
                                pDlg.Dismiss();
                                ShowToast(kind == "heroes" ? "Hero Background updated!" : "Marquee Logo updated!");
                                RefreshCurrentTab(preserveState: true);
                                RefreshLauncherSecondScreen();
                            }
                            catch (Exception ex)
                            {
                                pDlg.Dismiss();
                                UiKit.ShowMessageModal(this, "Download Failed", ex.Message);
                            }
                        };

                        row.AddView(tile);
                        UiKit.AnimateRiseUp(tile, idx, stepDelayMs: 18, travelDp: 12f);

                        _ = Task.Run(async () =>
                        {
                            var bmp = await SteamGridDbService.DownloadThumbnailAsync(item.ThumbUrl, ct);
                            if (bmp != null && !ct.IsCancellationRequested)
                            {
                                RunOnUiThread(() =>
                                {
                                    try { img.SetImageBitmap(bmp); } catch { }
                                });
                            }
                        }, ct);
                    }
                    gridHost.AddView(row);
                }
            }
            catch (System.OperationCanceledException) { }
            catch (Exception ex)
            {
                if (statusTv != null) statusTv.Text = $"Error: {ex.Message}";
            }
        }

        var dlg = UiKit.ShowModal(
            this,
            "SteamGridDB Artwork Scraper",
            "Scrape a custom Marquee Logo & Hero Background for Stardew Valley",
            (body, modalDlg) =>
            {
                body.AddView(UiKit.BodyText(this, theme, "Paste your free API key from steamgriddb.com/profile/preferences/api:", 12f, muted: true));
                tokenEt = UiKit.InputBox(this, theme, "SteamGridDB API Token", ApiKeyStore.SteamGridDb, password: true);
                var etLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
                etLp.TopMargin = UiKit.Dp(this, 6);
                tokenEt.LayoutParameters = etLp;
                body.AddView(tokenEt);

                var keyBtnRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
                keyBtnRow.SetClipChildren(false);
                keyBtnRow.SetClipToPadding(false);
                var kbLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
                kbLp.TopMargin = UiKit.Dp(this, 8);
                kbLp.BottomMargin = UiKit.Dp(this, 10);
                keyBtnRow.LayoutParameters = kbLp;

                keyBtnRow.AddView(UiKit.PrimaryButton(this, theme, "Save Token", () =>
                {
                    bool saved = ApiKeyStore.Save(steamGridDb: (tokenEt.Text ?? "").Trim());
                    ConfigManager.Current.SteamGridDbGameId = 0;
                    ConfigManager.Save();
                    ShowToast(saved ? "SteamGridDB token saved!" : "The token works now, but couldn't be saved for next time.");
                    _ = LoadArtworkGridAsync(activeKind);
                }));

                var autoBtn = UiKit.SecondaryButton(this, theme, "Auto-Scrape Best", async () =>
                {
                    var key = (tokenEt.Text ?? "").Trim();
                    if (string.IsNullOrEmpty(key)) { ShowToast("Enter your SteamGridDB API token first."); return; }
                    ApiKeyStore.Save(steamGridDb: key);
                    var (pDlg, _, _, _) = UiKit.ShowProgressModal(this, "Auto-Scraping Artwork", "Fetching top-rated Hero Background & Marquee Logo...");
                    try
                    {
                        await SteamGridDbService.AutoScrapeBestAsync(key);
                        pDlg.Dismiss();
                        ShowToast("Hero Background & Marquee Logo applied!");
                        RefreshCurrentTab(preserveState: true);
                        RefreshLauncherSecondScreen();
                    }
                    catch (Exception ex)
                    {
                        pDlg.Dismiss();
                        UiKit.ShowMessageModal(this, "Auto-Scrape Failed", ex.Message);
                    }
                }, icon: UiIconKind.Star);
                var aLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent);
                aLp.LeftMargin = UiKit.Dp(this, 8);
                autoBtn.LayoutParameters = aLp;
                keyBtnRow.AddView(autoBtn);

                var getKeyBtn = UiKit.SecondaryButton(this, theme, "Get Token", () => OpenExternalUrl("https://www.steamgriddb.com/profile/preferences/api"));
                var gkLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent);
                gkLp.LeftMargin = UiKit.Dp(this, 8);
                getKeyBtn.LayoutParameters = gkLp;
                keyBtnRow.AddView(getKeyBtn);
                body.AddView(keyBtnRow);

                body.AddView(UiKit.Divider(this, theme));

                var tabRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
                tabRow.SetClipChildren(false);
                tabRow.SetClipToPadding(false);
                var trLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
                trLp.TopMargin = UiKit.Dp(this, 6);
                trLp.BottomMargin = UiKit.Dp(this, 8);
                tabRow.LayoutParameters = trLp;

                void StyleTabs()
                {
                    if (heroTabBtn == null || logoTabBtn == null) return;
                    bool isHero = activeKind == "heroes";
                    heroTabBtn.Background = isHero
                        ? UiKit.RoundedBox(theme.Parse(theme.Primary), UiKit.Dp(this, UiKit.Corner))
                        : UiKit.RoundedBox(theme.Parse(theme.SurfaceElevated), UiKit.Dp(this, UiKit.Corner));
                    heroTabBtn.SetTextColor(isHero ? theme.Parse(theme.PrimaryText) : theme.Parse(theme.TextPrimary));
                    logoTabBtn.Background = !isHero
                        ? UiKit.RoundedBox(theme.Parse(theme.Primary), UiKit.Dp(this, UiKit.Corner))
                        : UiKit.RoundedBox(theme.Parse(theme.SurfaceElevated), UiKit.Dp(this, UiKit.Corner));
                    logoTabBtn.SetTextColor(!isHero ? theme.Parse(theme.PrimaryText) : theme.Parse(theme.TextPrimary));
                }

                heroTabBtn = UiKit.PrimaryButton(this, theme, "Hero Backgrounds", () => { activeKind = "heroes"; StyleTabs(); _ = LoadArtworkGridAsync("heroes"); });
                heroTabBtn.LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f);
                logoTabBtn = UiKit.SecondaryButton(this, theme, "Marquee Logos", () => { activeKind = "logos"; StyleTabs(); _ = LoadArtworkGridAsync("logos"); });
                var lLp = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f);
                lLp.LeftMargin = UiKit.Dp(this, 8);
                logoTabBtn.LayoutParameters = lLp;
                tabRow.AddView(heroTabBtn);
                tabRow.AddView(logoTabBtn);
                body.AddView(tabRow);

                statusTv = UiKit.BodyText(this, theme, "", 12f, muted: true);
                statusTv.SetPadding(0, 0, 0, UiKit.Dp(this, 8));
                body.AddView(statusTv);

                gridHost = new LinearLayout(this) { Orientation = Orientation.Vertical };
                gridHost.SetClipChildren(false);
                gridHost.SetClipToPadding(false);
                body.AddView(gridHost);

                StyleTabs();
                _ = LoadArtworkGridAsync("heroes");
            },
            new[]
            {
                new ModalAction("Reset Artwork", () =>
                {
                    SteamGridDbService.ClearArtwork();
                    ShowToast("Artwork reset to default.");
                    RefreshCurrentTab(preserveState: true);
                    RefreshLauncherSecondScreen();
                }, Danger: true),
                new ModalAction("Done", () => { }, Primary: true)
            },
            maxWidthDp: 560);

        dlg.DismissEvent += (_, _) =>
        {
            loadCts?.Cancel();
            ApplyImmersiveFullscreen();
        };
    }

    // ==================== Guided Setup & Extraction ====================

    public void OpenSetupWizard()
    {
        var status = SetupService.Inspect();
        var options = new List<ActionMenuOption>();
        if (status.HasCinderboxData)
        {
            options.Add(new ActionMenuOption(
                "One-Tap Import from Cinderbox",
                "Copy PC GameFiles & saves cleanly into /ValleyDuo/desktop/",
                PromptImportFromCinderbox,
                Highlight: true,
                Icon: UiIconKind.Folder));
        }
        options.Add(new ActionMenuOption(
            "Download PC Stardew Valley via Steam",
            "Sign in with QR code or password and pull verified 1.6.15 PC files",
            () => OpenSteamGameDownloadFlow(),
            Highlight: !status.HasCinderboxData,
            Icon: UiIconKind.Saves));
        options.Add(new ActionMenuOption(
            "Import PC GameFiles from Local Folder / microSD",
            "Point to a folder containing 'Stardew Valley.dll' and 'Content/'",
            PromptImportGameFilesFolder,
            Icon: UiIconKind.Folder));
        options.Add(new ActionMenuOption(
            "Extract / Repair SMAPI + Essential Pack + Valley Duo Mod",
            "Re-unpack core runtime, touch fixes, and the bundled dual-screen mod",
            () => RunCoreExtraction(force: true),
            Icon: UiIconKind.Refresh));

        UiKit.ShowActionMenu(this, "Valley Duo Guided Setup", "Choose how you want to set up Desktop Stardew Valley", options);
    }

    public async void RunCoreExtraction(bool force)
    {
        var (dlg, _, msgTv, _) = UiKit.ShowProgressModal(this, "Preparing Valley Duo Runtime", "Extracting SMAPI, Essential Controls Pack & Valley Duo mod...");
        try
        {
            var prog = new Progress<string>(msg => RunOnUiThread(() => msgTv.Text = msg));
            await SetupService.EnsureCoreRuntimeExtractedAsync(this, prog, forceReinstall: force);
            dlg.Dismiss();
            ShowToast("Runtime, Essential Pack, and Valley Duo mod ready!");
            RefreshCurrentTab(preserveState: true);
        }
        catch (Exception ex)
        {
            dlg.Dismiss();
            UiKit.ShowMessageModal(this, "Extraction Failed", ex.Message);
        }
    }

    public async void RunInstallEssentialPack()
    {
        var (dlg, _, _, _) = UiKit.ShowProgressModal(this, "Essential Controls Pack", "Installing CinderTap, LetMeRemap, UI Info Suite 2 Redux, SoManyMods & Essentials...");
        try
        {
            await Task.Run(() => SetupService.InstallBundledEssentialPack(Assets!));
            ConfigManager.Current.InstalledPackVersion = "pack-v11";
            ConfigManager.Save();
            dlg.Dismiss();
            ShowToast("Essential Controls & Touch Fixes Pack installed!");
            RefreshCurrentTab(preserveState: true);
        }
        catch (Exception ex)
        {
            dlg.Dismiss();
            UiKit.ShowMessageModal(this, "Install Failed", ex.Message);
        }
    }

    public void PromptImportFromCinderbox()
    {
        var theme = ThemeService.Active;
        bool impGame = AppPaths.HasCinderboxGameFiles && !AppPaths.HasValidGameFiles;
        bool impSaves = AppPaths.HasCinderboxSaves;
        bool impMods = AppPaths.HasCinderboxMods;

        UiKit.ShowModal(
            this,
            "Import from Cinderbox",
            "Copies safely into /ValleyDuo/desktop/ without touching Cinderbox",
            (body, dlg) =>
            {
                body.AddView(UiKit.BodyText(this, theme, "Quick One-Tap Imports:", 12f, muted: true));
                var quickRow = UiKit.GridRow(this, bottomMarginDp: 8);
                ((LinearLayout.LayoutParams)quickRow.LayoutParameters!).TopMargin = UiKit.Dp(this, 6);

                if (AppPaths.HasCinderboxMods)
                {
                    var mBtn = UiKit.PrimaryButton(this, theme, "Mods Only", () =>
                    {
                        dlg.Dismiss();
                        RunCinderboxImportDirect(false, false, true, "Importing Cinderbox Mods");
                    }, icon: UiIconKind.Mods);
                    var mLp = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f);
                    mLp.RightMargin = UiKit.Dp(this, 8);
                    mBtn.LayoutParameters = mLp;
                    quickRow.AddView(mBtn);
                }

                if (AppPaths.HasCinderboxSaves)
                {
                    var sBtn = UiKit.PrimaryButton(this, theme, "Saves Only", () =>
                    {
                        dlg.Dismiss();
                        RunCinderboxImportDirect(false, true, false, "Importing Cinderbox Saves");
                    }, icon: UiIconKind.Saves);
                    var sLp = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f);
                    sBtn.LayoutParameters = sLp;
                    quickRow.AddView(sBtn);
                }

                if (quickRow.ChildCount > 0)
                {
                    body.AddView(quickRow);
                    body.AddView(UiKit.Divider(this, theme));
                }

                body.AddView(UiKit.BodyText(this, theme, "Or pick custom items to import:", 12f, muted: true));
                body.AddView(UiKit.ToggleRow(this, theme, "PC Stardew Valley GameFiles", "Copies Stardew Valley.dll and Content/.", impGame, v => impGame = v));
                body.AddView(UiKit.Divider(this, theme));
                body.AddView(UiKit.ToggleRow(this, theme, "Save Files Only", "Existing Valley Duo saves are never overwritten.", impSaves, v => impSaves = v));
                body.AddView(UiKit.Divider(this, theme));
                body.AddView(UiKit.ToggleRow(this, theme, "Installed Mods Only", "Skips legacy Stardual so bundled Valley Duo stays clean.", impMods, v => impMods = v));
            },
            new[]
            {
                new ModalAction("Cancel", () => { }),
                new ModalAction("Import Selected", () =>
                {
                    if (!impGame && !impSaves && !impMods)
                    {
                        ShowToast("Select at least one item to import.");
                        return;
                    }
                    RunCinderboxImportDirect(impGame, impSaves, impMods, "Importing from Cinderbox");
                }, Primary: true)
            });
    }

    public void PromptImportCinderboxModsOnly()
    {
        UiKit.ShowConfirmModal(
            this,
            "Import Mods from Cinderbox?",
            "Copies ONLY your installed mods from /StardewValley/desktop/Mods/ into Valley Duo (skips legacy Stardual and keeps existing mods safe).",
            "Import Mods Only",
            () => RunCinderboxImportDirect(false, false, true, "Importing Cinderbox Mods"));
    }

    public void PromptImportCinderboxSavesOnly()
    {
        UiKit.ShowConfirmModal(
            this,
            "Import Saves from Cinderbox?",
            "Copies ONLY your save folders from /StardewValley/desktop/Saves/ into Valley Duo (existing Valley Duo saves are never overwritten).",
            "Import Saves Only",
            () => RunCinderboxImportDirect(false, true, false, "Importing Cinderbox Saves"));
    }

    public async void RunCinderboxImportDirect(bool includeGameFiles, bool includeSaves, bool includeMods, string title)
    {
        var (dlg, _, msgTv, _) = UiKit.ShowProgressModal(this, title, "Copying selected files into /ValleyDuo/desktop/...");
        try
        {
            var prog = new Progress<string>(m => RunOnUiThread(() => msgTv.Text = m));
            var keptSaves = await SetupService.ImportFromCinderboxAsync(includeGameFiles, includeSaves, includeMods, prog);
            dlg.Dismiss();
            if (keptSaves.Count > 0)
                UiKit.ShowMessageModal(this, "Import Finished",
                    $"These saves were not copied, because Valley Duo already has a different save with the same name:\n\n{string.Join("\n", keptSaves)}\n\nYour Valley Duo saves were not changed.");
            else
                ShowToast("Import from Cinderbox complete!");
            RefreshCurrentTab(preserveState: true);
        }
        catch (Exception ex)
        {
            dlg.Dismiss();
            UiKit.ShowMessageModal(this, "Import Failed", ex.Message);
        }
    }

    // ==================== Overhauled Custom Steam Sign-In Modal (QR Code + Password) ====================

    public void OpenSteamSignInDialog(Action? onSignedIn = null)
    {
        var theme = ThemeService.Active;
        CancellationTokenSource? qrCts = null;
        string latestQrUrl = "";
        Bitmap? currentQrBmp = null;

        Button? qrTabBtn = null;
        Button? passTabBtn = null;
        LinearLayout? qrPanel = null;
        LinearLayout? passPanel = null;
        ImageView? qrImage = null;
        TextView? qrStatusTv = null;
        Button? openSteamBtn = null;
        Button? copyLinkBtn = null;
        Button? retryQrBtn = null;
        EditText? userEt = null;
        EditText? passEt = null;
        Dialog? modalRef = null;

        async Task BeginQrFlowAsync()
        {
            qrCts?.Cancel();
            qrCts = new CancellationTokenSource();
            var ct = qrCts.Token;
            latestQrUrl = "";

            RunOnUiThread(() =>
            {
                if (qrStatusTv != null) qrStatusTv.Text = "Connecting to Steam servers...";
                if (openSteamBtn != null) openSteamBtn.Enabled = false;
                if (copyLinkBtn != null) copyLinkBtn.Enabled = false;
                if (retryQrBtn != null) retryQrBtn.Visibility = ViewStates.Gone;
                if (qrImage != null) qrImage.SetImageDrawable(null);
            });

            try
            {
                var res = await SteamAuthService.SignInWithQrAsync(
                    url => RunOnUiThread(() =>
                    {
                        latestQrUrl = url;
                        var bmp = SteamAuthService.RenderQrBitmap(url, 480);
                        if (bmp != null && qrImage != null)
                        {
                            try { currentQrBmp?.Recycle(); } catch { }
                            currentQrBmp = bmp;
                            qrImage.SetImageBitmap(bmp);
                        }
                        if (openSteamBtn != null) openSteamBtn.Enabled = true;
                        if (copyLinkBtn != null) copyLinkBtn.Enabled = true;
                        if (qrStatusTv != null)
                            qrStatusTv.Text = "Scan with the Steam Mobile app, or tap Open in Steam App below.";
                    }),
                    msg => RunOnUiThread(() => { if (qrStatusTv != null) qrStatusTv.Text = msg; }),
                    ct);

                RunOnUiThread(() =>
                {
                    modalRef?.Dismiss();
                    ShowToast($"Signed in to Steam as {res.AccountName}!");
                    RefreshCurrentTab(preserveState: true);
                    RefreshLauncherSecondScreen();
                    onSignedIn?.Invoke();
                });
            }
            catch (System.OperationCanceledException) { }
            catch (Exception ex)
            {
                RunOnUiThread(() =>
                {
                    if (qrStatusTv != null) qrStatusTv.Text = $"Connection issue: {ex.Message}";
                    if (retryQrBtn != null) retryQrBtn.Visibility = ViewStates.Visible;
                });
            }
        }

        modalRef = UiKit.ShowModal(
            this,
            "Sign in to Steam",
            "Used for PC Stardew Valley downloads & Steam Cloud saves",
            (body, dlg) =>
            {
                void SwitchMode(bool qr)
                {
                    if (qrPanel != null) qrPanel.Visibility = qr ? ViewStates.Visible : ViewStates.Gone;
                    if (passPanel != null) passPanel.Visibility = qr ? ViewStates.Gone : ViewStates.Visible;

                    if (qrTabBtn != null && passTabBtn != null)
                    {
                        qrTabBtn.Background = qr
                            ? UiKit.RoundedBox(theme.Parse(theme.Primary), UiKit.Dp(this, UiKit.Corner))
                            : UiKit.RoundedBox(theme.Parse(theme.SurfaceElevated), UiKit.Dp(this, UiKit.Corner));
                        qrTabBtn.SetTextColor(qr ? theme.Parse(theme.PrimaryText) : theme.Parse(theme.TextPrimary));

                        passTabBtn.Background = !qr
                            ? UiKit.RoundedBox(theme.Parse(theme.Primary), UiKit.Dp(this, UiKit.Corner))
                            : UiKit.RoundedBox(theme.Parse(theme.SurfaceElevated), UiKit.Dp(this, UiKit.Corner));
                        passTabBtn.SetTextColor(!qr ? theme.Parse(theme.PrimaryText) : theme.Parse(theme.TextPrimary));
                    }

                    if (qr) _ = BeginQrFlowAsync();
                    else qrCts?.Cancel();
                }

                var seg = new LinearLayout(this) { Orientation = Orientation.Horizontal };
                seg.SetClipChildren(false);
                seg.SetClipToPadding(false);
                var sLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
                sLp.BottomMargin = UiKit.Dp(this, 14);
                seg.LayoutParameters = sLp;

                qrTabBtn = UiKit.PrimaryButton(this, theme, "QR Code / Steam App", () => SwitchMode(true));
                qrTabBtn.LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f);

                passTabBtn = UiKit.SecondaryButton(this, theme, "Username & Password", () => SwitchMode(false));
                var pTabLp = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f);
                pTabLp.LeftMargin = UiKit.Dp(this, 8);
                passTabBtn.LayoutParameters = pTabLp;

                seg.AddView(qrTabBtn);
                seg.AddView(passTabBtn);
                body.AddView(seg);

                // QR Panel. On a short screen the code goes next to its buttons, or part of it would be cut off.
                var metrics = Resources!.DisplayMetrics!;
                bool sideBySide = metrics.WidthPixels > metrics.HeightPixels && metrics.HeightPixels < UiKit.Dp(this, 600);
                qrPanel = new LinearLayout(this) { Orientation = sideBySide ? Orientation.Horizontal : Orientation.Vertical };
                qrPanel.SetGravity(sideBySide ? GravityFlags.CenterVertical : GravityFlags.CenterHorizontal);
                var qrSide = qrPanel;
                if (sideBySide)
                {
                    qrSide = new LinearLayout(this) { Orientation = Orientation.Vertical };
                    qrSide.SetGravity(GravityFlags.Center);
                    qrSide.SetClipChildren(false);
                    qrSide.SetClipToPadding(false);
                    qrPanel.SetClipChildren(false);
                    qrPanel.SetClipToPadding(false);
                }

                var qrFrame = new FrameLayout(this) { ClipToOutline = true };
                qrFrame.Background = UiKit.RoundedBox(Color.White, UiKit.Dp(this, 10));
                int qPad = UiKit.Dp(this, 3);
                qrFrame.SetPadding(qPad, qPad, qPad, qPad);
                qrImage = new ImageView(this);
                qrImage.SetScaleType(ImageView.ScaleType.FitCenter);
                int qrSize = UiKit.Dp(this, sideBySide ? 168 : 196);
                qrFrame.AddView(qrImage, new FrameLayout.LayoutParams(qrSize, qrSize, GravityFlags.Center));
                var qfLp = new LinearLayout.LayoutParams(qrSize + qPad * 2, qrSize + qPad * 2);
                qfLp.BottomMargin = UiKit.Dp(this, 12);
                qrPanel.AddView(qrFrame, qfLp);
                if (sideBySide) qrPanel.AddView(qrSide, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f) { LeftMargin = UiKit.Dp(this, 12) });

                qrStatusTv = UiKit.BodyText(this, theme, "Connecting to Steam servers...", 12.5f);
                qrStatusTv.Gravity = GravityFlags.Center;
                qrStatusTv.SetPadding(UiKit.Dp(this, 8), 0, UiKit.Dp(this, 8), UiKit.Dp(this, 12));
                qrSide.AddView(qrStatusTv);

                var qrBtnRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
                qrBtnRow.SetClipChildren(false);
                qrBtnRow.SetClipToPadding(false);
                qrBtnRow.SetGravity(GravityFlags.Center);

                openSteamBtn = UiKit.PrimaryButton(this, theme, "Open in Steam App", () =>
                {
                    if (!string.IsNullOrEmpty(latestQrUrl)) OpenExternalUrl(latestQrUrl);
                });
                openSteamBtn.Enabled = false;
                qrBtnRow.AddView(openSteamBtn);

                copyLinkBtn = UiKit.SecondaryButton(this, theme, "Copy Link", () =>
                {
                    if (!string.IsNullOrEmpty(latestQrUrl))
                    {
                        CopyToClipboard("Steam Login Link", latestQrUrl);
                        ShowToast("Steam sign-in link copied!");
                    }
                });
                copyLinkBtn.Enabled = false;
                var clLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent);
                clLp.LeftMargin = UiKit.Dp(this, 8);
                copyLinkBtn.LayoutParameters = clLp;
                qrBtnRow.AddView(copyLinkBtn);
                qrSide.AddView(qrBtnRow);

                retryQrBtn = UiKit.SecondaryButton(this, theme, "Retry Connection", () => _ = BeginQrFlowAsync(), icon: UiIconKind.Refresh);
                retryQrBtn.Visibility = ViewStates.Gone;
                var rtLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent);
                rtLp.TopMargin = UiKit.Dp(this, 10);
                retryQrBtn.LayoutParameters = rtLp;
                qrSide.AddView(retryQrBtn);

                body.AddView(qrPanel);

                // Password Panel
                passPanel = new LinearLayout(this) { Orientation = Orientation.Vertical, Visibility = ViewStates.Gone };
                passPanel.AddView(UiKit.BodyText(this, theme,
                    "Supports Steam Guard Email, Mobile Authenticator TOTP, and Steam Mobile App approval.", 12.5f));

                userEt = UiKit.InputBox(this, theme, "Steam Username", ConfigManager.Current.SteamAccountName);
                var uLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
                uLp.TopMargin = UiKit.Dp(this, 10);
                userEt.LayoutParameters = uLp;
                passPanel.AddView(userEt);

                passEt = UiKit.InputBox(this, theme, "Steam Password", "", password: true);
                var pLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
                pLp.TopMargin = UiKit.Dp(this, 8);
                passEt.LayoutParameters = pLp;
                passPanel.AddView(passEt);

                var signInBtn = UiKit.PrimaryButton(this, theme, "Sign In with Password", async () =>
                {
                    var user = (userEt.Text ?? "").Trim();
                    var pass = passEt.Text ?? "";
                    if (string.IsNullOrEmpty(user) || string.IsNullOrEmpty(pass))
                    {
                        ShowToast("Enter both your Steam username and password.");
                        return;
                    }

                    var cts = new CancellationTokenSource();
                    var (progDlg, _, msgTv, _) = UiKit.ShowProgressModal(this, "Signing in to Steam", "Connecting to Steam servers...", () => cts.Cancel());
                    try
                    {
                        var res = await SteamAuthService.SignInWithCredentialsAsync(
                            user, pass, PromptSteam2FaAsync,
                            msg => RunOnUiThread(() => msgTv.Text = msg),
                            cts.Token);
                        progDlg.Dismiss();
                        dlg.Dismiss();
                        ShowToast($"Signed in to Steam as {res.AccountName}!");
                        RefreshCurrentTab(preserveState: true);
                        RefreshLauncherSecondScreen();
                        onSignedIn?.Invoke();
                    }
                    catch (System.OperationCanceledException)
                    {
                        progDlg.Dismiss();
                        ShowToast("Steam sign-in cancelled.");
                    }
                    catch (Exception ex)
                    {
                        progDlg.Dismiss();
                        UiKit.ShowMessageModal(this, "Steam Sign-In Error", ex.Message);
                    }
                });
                var siLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
                siLp.TopMargin = UiKit.Dp(this, 14);
                signInBtn.LayoutParameters = siLp;
                passPanel.AddView(signInBtn);

                body.AddView(passPanel);

                SwitchMode(true);
            },
            maxWidthDp: 490);

        modalRef.DismissEvent += (_, _) =>
        {
            qrCts?.Cancel();
            try { currentQrBmp?.Recycle(); } catch { }
            ApplyImmersiveFullscreen();
        };
    }

    public async void OpenSteamGameDownloadFlow(bool forceRedownload = false)
    {
        if (!SteamAuthService.IsSignedIn)
        {
            OpenSteamSignInDialog(onSignedIn: () => OpenSteamGameDownloadFlow(forceRedownload));
            return;
        }

        var (checkDlg, _, _, _) = UiKit.ShowProgressModal(this, "Steam — Stardew Valley", "Fetching available PC branches...");
        try
        {
            var svc = new SteamDownloadService();
            var branches = await svc.FetchBranchesAsync();
            checkDlg.Dismiss();

            if (branches.Count <= 1)
            {
                StartSteamDepotDownload(branches.Count == 1 ? branches[0].Name : "public", forceRedownload);
                return;
            }

            var opts = branches.ConvertAll(b => new ActionMenuOption(
                b.Name == "public" ? "public (Recommended)" : b.Name,
                b.Name == "public" ? $"Latest Desktop 1.6.15  •  Build {b.BuildId}" : $"Build {b.BuildId}",
                () => StartSteamDepotDownload(b.Name, forceRedownload),
                Current: b.Name == "public"));

            UiKit.ShowActionMenu(this, "Select Stardew Valley Branch", "Choose the PC depot branch to download", opts);
        }
        catch (Exception ex)
        {
            checkDlg.Dismiss();
            StartSteamDepotDownload("public", forceRedownload);
            ShowToast($"Branch check fallback to public: {ex.Message}");
        }
    }

    private async void StartSteamDepotDownload(string branch, bool forceRedownload = false)
    {
        var cts = new CancellationTokenSource();
        AskForNotifications();
        KeepAliveService.AcquireDownloadHold(this, $"Downloading Stardew Valley ({branch})...");
        Window?.AddFlags(WindowManagerFlags.KeepScreenOn);

        var (dlg, bar, msgTv, subTv) = UiKit.ShowProgressModal(
            this,
            forceRedownload ? $"Re-Downloading Stardew Valley ({branch})" : $"Downloading Stardew Valley ({branch})",
            "Connecting to Steam CDN...",
            onCancel: () => cts.Cancel(),
            onScreenOff: EnterScreenOffMode);

        long lastNotifMs = 0;
        try
        {
            var svc = new SteamDownloadService();
            var prog = new Progress<SteamDownloadProgress>(st => RunOnUiThread(() =>
            {
                bar.Indeterminate = st.TotalBytes <= 0;
                bar.Progress = st.Percent;
                msgTv.Text = st.StatusMessage;
                if (st.TotalBytes > 0)
                {
                    double mbDone = st.DownloadedBytes / (1024.0 * 1024.0);
                    double mbTot = st.TotalBytes / (1024.0 * 1024.0);
                    string speedStr = st.SpeedBytesPerSec >= 1024 * 1024
                        ? $"{st.SpeedBytesPerSec / (1024.0 * 1024.0):F1} MB/s"
                        : st.SpeedBytesPerSec >= 1024
                            ? $"{st.SpeedBytesPerSec / 1024.0:F0} KB/s"
                            : "—";
                    subTv.Text = $"{st.Percent}%  •  {mbDone:F1} / {mbTot:F1} MB  •  {speedStr}  •  {st.CompletedFiles}/{st.TotalFiles} files";

                    long now = SystemClock.UptimeMillis();
                    if (now - lastNotifMs >= 1500)
                    {
                        lastNotifMs = now;
                        KeepAliveService.StartOrUpdate(this, $"Stardew Valley {st.Percent}% ({speedStr})");
                    }
                }
            }));

            await svc.DownloadStardewValleyAsync(branch, prog, cts.Token, forceRedownload);
            dlg.Dismiss();
            ExitScreenOffMode();
            ShowToast("Stardew Valley PC files downloaded & verified!");
            RefreshCurrentTab(preserveState: true);
        }
        catch (System.OperationCanceledException)
        {
            dlg.Dismiss();
            ExitScreenOffMode();
            ShowToast("Steam download cancelled (partial progress saved for resume).");
        }
        catch (Exception ex)
        {
            dlg.Dismiss();
            ExitScreenOffMode();
            UiKit.ShowMessageModal(this, "Steam Download Error", ex.Message);
        }
        finally
        {
            KeepAliveService.ReleaseDownloadHold(this);
            ApplyKeepRunningState();
        }
    }

    public void PromptImportGameFilesFolder()
    {
        var theme = ThemeService.Active;
        EditText? et = null;

        UiKit.ShowModal(
            this,
            "Import PC GameFiles Folder",
            "Point to a folder containing 'Stardew Valley.dll' and 'Content/'",
            (body, _) =>
            {
                body.AddView(UiKit.BodyText(this, theme, "Enter the full path on internal storage or microSD:", 12.5f));
                et = UiKit.InputBox(this, theme, "/storage/emulated/0/Download/Stardew Valley", "/storage/emulated/0/Download/Stardew Valley");
                var eLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
                eLp.TopMargin = UiKit.Dp(this, 10);
                et.LayoutParameters = eLp;
                body.AddView(et);
            },
            new[]
            {
                new ModalAction("Cancel", () => { }),
                new ModalAction("Import", async () =>
                {
                    var path = (et?.Text ?? "").Trim();
                    if (string.IsNullOrEmpty(path)) return;
                    var (dlg, _, msgTv, _) = UiKit.ShowProgressModal(this, "Importing GameFiles", "Copying PC Stardew Valley files...");
                    try
                    {
                        var prog = new Progress<string>(m => RunOnUiThread(() => msgTv.Text = m));
                        await SetupService.ImportGameFilesFromFolderAsync(path, prog);
                        dlg.Dismiss();
                        ShowToast("PC Stardew Valley files imported!");
                        RefreshCurrentTab(preserveState: true);
                    }
                    catch (Exception ex)
                    {
                        dlg.Dismiss();
                        UiKit.ShowMessageModal(this, "Import Failed", ex.Message);
                    }
                }, Primary: true)
            });
    }

    private Task<string> PromptSteam2FaAsync(string promptMessage, bool previousWrong)
    {
        var tcs = new TaskCompletionSource<string>();
        RunOnUiThread(() =>
        {
            var theme = ThemeService.Active;
            EditText? et = null;
            UiKit.ShowModal(
                this,
                "Steam Guard 2FA",
                previousWrong ? "Previous code was incorrect — please try again" : "Two-factor verification required",
                (body, _) =>
                {
                    body.AddView(UiKit.BodyText(this, theme, promptMessage, 13f));
                    et = UiKit.InputBox(this, theme, "Enter Steam Guard code...");
                    var eLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
                    eLp.TopMargin = UiKit.Dp(this, 10);
                    et.LayoutParameters = eLp;
                    body.AddView(et);
                },
                new[]
                {
                    new ModalAction("Cancel", () => tcs.TrySetCanceled()),
                    new ModalAction("Submit", () => tcs.TrySetResult((et?.Text ?? "").Trim()), Primary: true)
                },
                cancelable: false);
        });
        return tcs.Task;
    }

    // ==================== In-App Updater (Native PackageInstaller Session — ZERO File Explorer!) ====================

    public async void CheckForAppUpdateInteractive()
    {
        var (dlg, _, _, _) = UiKit.ShowProgressModal(this, "Checking for Updates", $"Checking github.com/{AppUpdaterService.AppRepoOwner}/{AppUpdaterService.AppRepoName}...");
        try
        {
            var info = await AppUpdaterService.CheckAppUpdateAsync(this, ConfigManager.Current.IncludePrereleaseUpdates);
            dlg.Dismiss();
            if (!info.IsUpdateAvailable)
            {
                ShowToast($"Valley Duo v{info.CurrentVersion} is up to date!");
                return;
            }
            _pendingAppUpdate = info;
            PromptAndInstallAppUpdate(info);
        }
        catch (Exception ex)
        {
            dlg.Dismiss();
            ShowToast($"Update check failed: {ex.Message}");
        }
    }

    public void PromptAndInstallAppUpdate(ReleaseUpdateInfo info)
    {
        var theme = ThemeService.Active;
        string cleanNotes = FormatCleanReleaseNotes(info.Changelog);

        UiKit.ShowModal(
            this,
            "Update Available",
            null,
            (body, _) =>
            {
                // Strictly non-focusable version badge & notes so ONLY X, Later, and Download Now can be highlighted!
                var pillRow = new LinearLayout(this)
                {
                    Orientation = Orientation.Horizontal,
                    Focusable = false,
                    FocusableInTouchMode = false,
                    Clickable = false
                };
                UiKit.DisableSystemFocusWash(pillRow);
                pillRow.SetGravity(GravityFlags.CenterVertical);
                var prLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
                prLp.BottomMargin = UiKit.Dp(this, 14);
                pillRow.LayoutParameters = prLp;

                var verBadge = UiKit.Pill(
                    this,
                    $"v{info.CurrentVersion}  →  v{info.LatestVersion}",
                    theme.Parse(theme.SurfaceElevated),
                    theme.Parse(theme.TextPrimary));
                verBadge.Focusable = false;
                verBadge.FocusableInTouchMode = false;
                verBadge.Clickable = false;
                pillRow.AddView(verBadge);

                if (info.AssetSizeBytes > 0)
                {
                    var sizeBadge = UiKit.Pill(
                        this,
                        $"{info.AssetSizeBytes / (1024.0 * 1024.0):F1} MB",
                        Color.Transparent,
                        theme.Parse(theme.TextMuted));
                    sizeBadge.Focusable = false;
                    sizeBadge.FocusableInTouchMode = false;
                    sizeBadge.Clickable = false;
                    var sLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent);
                    sLp.LeftMargin = UiKit.Dp(this, 8);
                    sizeBadge.LayoutParameters = sLp;
                    pillRow.AddView(sizeBadge);
                }
                body.AddView(pillRow);

                var tv = UiKit.BodyText(this, theme, cleanNotes, 13f);
                tv.Focusable = false;
                tv.FocusableInTouchMode = false;
                tv.Clickable = false;
                tv.SetLineSpacing(0f, 1.32f);
                body.AddView(tv);
            },
            new[]
            {
                new ModalAction("Later", () => { }),
                new ModalAction("Download Now", async () =>
                {
                    if (!AppUpdaterService.CanInstallPackages(this))
                    {
                        UiKit.ShowConfirmModal(
                            this,
                            "Allow App Installs",
                            "Android requires permission to install updates from Valley Duo. Enable 'Allow from this source' and return to install.",
                            "Open Settings",
                            () => AppUpdaterService.RequestInstallPermission(this));
                        return;
                    }

                    var cts = new CancellationTokenSource();
                    var (dlDlg, bar, msgTv, subTv) = UiKit.ShowProgressModal(this, $"Updating to v{info.LatestVersion}", "Starting download...", () => cts.Cancel());

                    try
                    {
                        var prog = new Progress<UpdateDownloadProgress>(p => RunOnUiThread(() =>
                        {
                            bar.Indeterminate = p.TotalBytes <= 1;
                            bar.Progress = p.Percent;
                            msgTv.Text = p.Stage;
                            if (p.TotalBytes > 1)
                            {
                                double mbDone = p.BytesDownloaded / (1024.0 * 1024.0);
                                double mbTot = p.TotalBytes / (1024.0 * 1024.0);
                                double mbps = p.SpeedBytesPerSec / (1024.0 * 1024.0);
                                subTv.Text = $"{p.Percent}%  •  {mbDone:F1} / {mbTot:F1} MB  •  {mbps:F1} MB/s";
                            }
                        }));

                        var verifiedApk = await AppUpdaterService.DownloadAndVerifyApkAsync(this, info, prog, cts.Token);

                        // Commit cleanly via Android's native PackageInstaller Session API (NEVER opens a file explorer!)
                        await AppUpdaterService.InstallApkViaSessionAsync(
                            this,
                            verifiedApk,
                            onStatus: s => RunOnUiThread(() => { bar.Indeterminate = true; msgTv.Text = s; }),
                            onError: err => RunOnUiThread(() => UiKit.ShowMessageModal(this, "Install Error", err)));

                        dlDlg.Dismiss();
                    }
                    catch (System.OperationCanceledException)
                    {
                        dlDlg.Dismiss();
                        ShowToast("Update download cancelled.");
                    }
                    catch (Exception ex)
                    {
                        dlDlg.Dismiss();
                        UiKit.ShowMessageModal(this, "Update Error", ex.Message);
                    }
                }, Primary: true)
            },
            maxWidthDp: 460);
    }

    private static string FormatCleanReleaseNotes(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return "Includes the latest stability fixes, UI polish, and dual-screen companion improvements.";

        var lines = new List<string>();
        foreach (var line in raw.Split('\n'))
        {
            var trimmed = line.Trim();
            if (string.IsNullOrEmpty(trimmed)) continue;
            if (trimmed.StartsWith("## ", StringComparison.Ordinal)) continue;
            if (trimmed.StartsWith("**Signing Certificate", StringComparison.OrdinalIgnoreCase)) continue;

            if (trimmed.StartsWith("### ", StringComparison.Ordinal))
            {
                if (lines.Count > 0) lines.Add("");
                lines.Add(trimmed.Substring(4).Replace("**", "").Trim());
                continue;
            }

            if (trimmed.StartsWith("- ", StringComparison.Ordinal) || trimmed.StartsWith("* ", StringComparison.Ordinal))
                trimmed = "• " + trimmed.Substring(2);

            trimmed = trimmed.Replace("**", "").Replace("`", "");
            lines.Add(trimmed);
            if (lines.Count >= 12) break;
        }

        string text = string.Join("\n", lines).Trim();
        if (text.Length > 620) text = text.Substring(0, 620).TrimEnd() + "…";
        return string.IsNullOrEmpty(text)
            ? "Includes the latest stability fixes, UI polish, and dual-screen companion improvements."
            : text;
    }

    public async void CheckAndUpdateSmapiInteractive()
    {
        var (dlg, _, _, _) = UiKit.ShowProgressModal(this, "Checking SMAPI", "Checking Ekyso/SMAPI-For-Cinderbox...");
        try
        {
            var info = await AppUpdaterService.CheckSmapiUpdateAsync();
            dlg.Dismiss();
            if (!info.IsUpdateAvailable)
            {
                ShowToast($"SMAPI v{info.CurrentVersion} is already up to date!");
                return;
            }
            UiKit.ShowConfirmModal(
                this,
                $"Update SMAPI to v{info.LatestVersion}?",
                $"Current: v{info.CurrentVersion}\n\n{info.Changelog}",
                "Update SMAPI",
                async () =>
                {
                    using var cts = new CancellationTokenSource();
                    var (dl, bar, msgTv, _) = UiKit.ShowProgressModal(this, "Updating SMAPI", "Downloading smapi-internal.zip...", () => cts.Cancel());
                    try
                    {
                        var prog = new Progress<UpdateDownloadProgress>(p => RunOnUiThread(() =>
                        {
                            bar.Indeterminate = p.Percent <= 0;
                            bar.Progress = p.Percent;
                            msgTv.Text = $"Downloading SMAPI... {p.Percent}%";
                        }));
                        await SetupService.InstallSmapiFromOnlineAsync(info, prog, cts.Token);
                        dl.Dismiss();
                        ShowToast($"SMAPI updated to v{info.LatestVersion}!");
                        RefreshCurrentTab(preserveState: true);
                    }
                    catch (System.OperationCanceledException) { dl.Dismiss(); ShowToast("SMAPI update cancelled."); }
                    catch (Exception ex) { dl.Dismiss(); UiKit.ShowMessageModal(this, "SMAPI Update Failed", ex.Message); }
                });
        }
        catch (Exception ex) { dlg.Dismiss(); ShowToast($"Check failed: {ex.Message}"); }
    }

    public async void CheckAndUpdateEssentialPackInteractive()
    {
        var (dlg, _, _, _) = UiKit.ShowProgressModal(this, "Checking Essential Pack", "Checking Ekyso/cinderbox-essentials...");
        try
        {
            var info = await AppUpdaterService.CheckEssentialPackUpdateAsync();
            dlg.Dismiss();
            if (!info.IsUpdateAvailable)
            {
                ShowToast($"Essential Controls Pack ({info.CurrentVersion}) is up to date!");
                return;
            }
            UiKit.ShowConfirmModal(
                this,
                $"Update Essential Pack to {info.LatestVersion}?",
                $"Current: {info.CurrentVersion}\n\n{info.Changelog}",
                "Update Pack",
                async () =>
                {
                    using var cts = new CancellationTokenSource();
                    var (dl, bar, msgTv, _) = UiKit.ShowProgressModal(this, "Updating Essential Pack", "Downloading cinderbox-pack.zip...", () => cts.Cancel());
                    try
                    {
                        var prog = new Progress<UpdateDownloadProgress>(p => RunOnUiThread(() =>
                        {
                            bar.Indeterminate = p.Percent <= 0;
                            bar.Progress = p.Percent;
                            msgTv.Text = $"Downloading Essential Pack... {p.Percent}%";
                        }));
                        await SetupService.InstallEssentialPackFromOnlineAsync(info, prog, cts.Token);
                        dl.Dismiss();
                        ShowToast($"Essential Pack updated to {info.LatestVersion}!");
                        RefreshCurrentTab(preserveState: true);
                    }
                    catch (System.OperationCanceledException) { dl.Dismiss(); ShowToast("Essential Pack update cancelled."); }
                    catch (Exception ex) { dl.Dismiss(); UiKit.ShowMessageModal(this, "Pack Update Failed", ex.Message); }
                });
        }
        catch (Exception ex) { dlg.Dismiss(); ShowToast($"Check failed: {ex.Message}"); }
    }

    // ==================== Local Mod Picker, Share & Permissions ====================

    public void PickLocalModArchive()
    {
        var intent = new Intent(Intent.ActionOpenDocument);
        intent.AddCategory(Intent.CategoryOpenable);
        intent.SetType("*/*");
        intent.PutExtra(Intent.ExtraAllowMultiple, true);
        StartActivityForResult(intent, RequestPickModArchiveCode);
    }

    protected override async void OnActivityResult(int requestCode, Result resultCode, Intent? data)
    {
        base.OnActivityResult(requestCode, resultCode, data);
        if (requestCode == RequestPickModArchiveCode && resultCode == Result.Ok && data != null)
        {
            var uris = new List<Android.Net.Uri>();
            if (data.ClipData != null)
            {
                for (int i = 0; i < data.ClipData.ItemCount; i++)
                {
                    var u = data.ClipData.GetItemAt(i)?.Uri;
                    if (u != null) uris.Add(u);
                }
            }
            else if (data.Data != null)
            {
                uris.Add(data.Data);
            }

            if (uris.Count == 0) return;

            var (dlg, _, msgTv, _) = UiKit.ShowProgressModal(this, "Installing Mods", $"Installing {uris.Count} archive(s)...");
            try
            {
                int totalInstalled = 0;
                var problems = new List<string>();
                foreach (var uri in uris)
                {
                    var name = ResolveDisplayName(uri) ?? "mod.zip";
                    var prog = new Progress<string>(m => RunOnUiThread(() => msgTv.Text = m));
                    // One bad file must not stop the others from installing.
                    try
                    {
                        // Opening a file from cloud storage can download it first, so not on the screen's thread.
                        using var stream = await Task.Run(() => ContentResolver?.OpenInputStream(uri))
                            ?? throw new IOException("Android could not open this file.");
                        var done = await ModManagerService.InstallModArchiveDetailedAsync(stream, name, prog);
                        totalInstalled += done.Installed.Count;
                        problems.AddRange(done.Notes);
                    }
                    catch (Exception ex) { problems.Add($"{name}: {ex.Message}"); }
                }
                dlg.Dismiss();
                RefreshCurrentTab(preserveState: true);
                if (problems.Count > 0)
                    UiKit.ShowMessageModal(this, totalInstalled > 0 ? $"Installed {totalInstalled} mod(s)" : "Nothing was installed", string.Join("\n\n", problems));
                else
                    ShowToast($"Installed {totalInstalled} mod(s)!");
            }
            catch (Exception ex)
            {
                dlg.Dismiss();
                UiKit.ShowMessageModal(this, "Mod Install Failed", ex.Message);
            }
        }
    }

    private string? ResolveDisplayName(Android.Net.Uri uri)
    {
        try
        {
            using var cursor = ContentResolver?.Query(uri, null, null, null, null);
            if (cursor != null && cursor.MoveToFirst())
            {
                int idx = cursor.GetColumnIndex(IOpenableColumns.DisplayName);
                if (idx >= 0) return cursor.GetString(idx);
            }
        }
        catch { }
        return uri.LastPathSegment;
    }

    public void ShareLatestSmapiLog()
    {
        if (!File.Exists(AppPaths.SmapiLatestLog))
        {
            ShowToast("No SMAPI log to share yet.");
            return;
        }
        try
        {
            var tmp = Path.Combine(CacheDir!.AbsolutePath, "SMAPI-latest.txt");
            File.Copy(AppPaths.SmapiLatestLog, tmp, overwrite: true);
            var uri = FileProvider.GetUriForFile(this, AppPaths.FileProviderAuthority, new Java.IO.File(tmp));
            var intent = new Intent(Intent.ActionSend);
            intent.SetType("text/plain");
            intent.PutExtra(Intent.ExtraStream, uri);
            intent.AddFlags(ActivityFlags.GrantReadUriPermission);
            StartActivity(Intent.CreateChooser(intent, "Share SMAPI Log"));
        }
        catch (Exception ex) { ShowToast($"Share failed: {ex.Message}"); }
    }

    public void OpenExternalUrl(string url)
    {
        try { StartActivity(new Intent(Intent.ActionView, Android.Net.Uri.Parse(url))); }
        catch (Exception ex) { ShowToast($"Could not open link: {ex.Message}"); }
    }

    public void CopyToClipboard(string label, string text)
    {
        var cm = GetSystemService(ClipboardService) as ClipboardManager;
        if (cm != null) cm.PrimaryClip = ClipData.NewPlainText(label, text);
    }

    public void ShowToast(string msg) => RunOnUiThread(() => Toast.MakeText(this, msg, ToastLength.Short)?.Show());

    private bool HasStoragePermission()
    {
        if (Build.VERSION.SdkInt >= BuildVersionCodes.R)
            return Android.OS.Environment.IsExternalStorageManager;
        return ContextCompat.CheckSelfPermission(this, Manifest.Permission.WriteExternalStorage) == Permission.Granted;
    }

    private void PromptStoragePermission()
    {
        if (_storagePrompt is { IsShowing: true }) return;
        _storagePrompt = UiKit.ShowModal(
            this,
            "Storage Access Needed",
            "Required for Desktop Stardew Valley files, mods & saves",
            (body, _) =>
            {
                body.AddView(UiKit.BodyText(this, ThemeService.Active,
                    $"Valley Duo stores Desktop Stardew Valley files, mods, and saves in /storage/emulated/0/{AppPaths.RootFolderName}/ so you can manage them easily even on Android 16.",
                    13.5f));
            },
            new[]
            {
                new ModalAction("Grant Access", () =>
                {
                    if (Build.VERSION.SdkInt >= BuildVersionCodes.R)
                    {
                        try
                        {
                            var intent = new Intent(Settings.ActionManageAppAllFilesAccessPermission,
                                Android.Net.Uri.Parse($"package:{PackageName}"));
                            StartActivity(intent);
                        }
                        catch
                        {
                            StartActivity(new Intent(Settings.ActionManageAllFilesAccessPermission));
                        }
                    }
                    else if (_askedForStorage && !ActivityCompat.ShouldShowRequestPermissionRationale(this, Manifest.Permission.WriteExternalStorage))
                    {
                        // After "Don't ask again", Android ignores the request. Only its settings page can allow it now.
                        StartActivity(new Intent(Settings.ActionApplicationDetailsSettings, Android.Net.Uri.Parse($"package:{PackageName}")));
                    }
                    else
                    {
                        _askedForStorage = true;
                        ActivityCompat.RequestPermissions(this,
                            new[] { Manifest.Permission.ReadExternalStorage, Manifest.Permission.WriteExternalStorage },
                            RequestStorageCode);
                    }
                }, Primary: true)
            },
            cancelable: false);
    }
}
