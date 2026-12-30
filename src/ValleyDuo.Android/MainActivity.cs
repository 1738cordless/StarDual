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
    private CursorHost? _contentHost;
    private ScrollView? _activeScrollView;
    private ModsView? _modsView;
    private SectionPage? _sectionPage;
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
        KeepAliveService.AcquireDownloadHold(this, "The screens are off. Valley Duo is still working.");
        _secondScreen?.SetBlackout(true);

        var dlg = new Dialog(this, Android.Resource.Style.ThemeTranslucentNoTitleBarFullScreen);
        dlg.RequestWindowFeature((int)WindowFeatures.NoTitle);
        dlg.SetCancelable(true);
        dlg.SetCanceledOnTouchOutside(false);

        var black = new FrameLayout(this) { Clickable = true, Focusable = true };
        black.SetBackgroundColor(Color.Black);

        var hint = new TextView(this)
        {
            Text = "Both screens are off. Valley Duo keeps working.\nDouble-tap or press B to wake them.",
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
                UiMotion.FadeOutLater(hint, 1400);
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
        UiMotion.FadeOutLater(hint, 2200, 600);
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
                    // Scrolled away by touch: show what is selected first, so A can't start the game unseen.
                    if (_currentTab == 0 && !cur.GetGlobalVisibleRect(new Rect()))
                    {
                        UiKit.FocusAndScrollIntoView(cur, _activeScrollView);
                        return true;
                    }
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
                if (_sectionPage != null)
                {
                    _sectionPage.HandleShoulder(right: e.KeyCode == Keycode.ButtonR1);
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
        _contentHost?.ControllerUsed();
        if (_modsView != null) return _modsView.Move(dir);
        if (_sectionPage != null) return _sectionPage.Move(dir);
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

            _contentHost = new CursorHost(this);
            _contentHost.SetClipChildren(true);
            _contentHost.SetClipToPadding(true);
            _contentHost.LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, 0, 1f);
            _shellRoot.AddView(_contentHost);

            SetContentView(_shellRoot);
            UiKit.DisableSystemFocusWashRecursive(Window?.DecorView);
            ViewCompat.RequestApplyInsets(_shellRoot);
        }


        RenderCurrentTabInternal(preserveState, savedScrollY, savedFocusKey);
        RefreshLauncherSecondScreen();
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
        if (tabIndex == 3) SavesAndLogsView.OpenOn(log: openLogsSubTab);
        RebuildShellUi(preserveState: false);
    }

    public void NavigateBackToHome()
    {
        _currentTab = 0;
        RebuildShellUi(preserveState: false, explicitFocusKey: _returnHomeFocusKey);
    }

    public void OnHomeSnapshotChanged()
    {
        if (_contentHost == null) return;
        UiMotion.WhenPageIsStill(_contentHost, () =>
        {
            if (_currentTab == 0 && !IsFinishing && !IsDestroyed) RefreshCurrentTab(preserveState: true);
        });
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
        int restingScrollY = preserveState && _activeScrollView != null ? UiMotion.RestingY(_activeScrollView) : savedScrollY;
        var theme = ThemeService.Active;
        // It stays still while pages move over it, and follows the artwork when that changes.
        _shellRoot!.Background = new Backdrop(this, theme);
        if (_currentTab == 1 && preserveState && _modsView != null && ReferenceEquals(_modsView.Theme, theme))
        {
            // The mods page updates itself in place, so its scroll position and pictures stay put.
            _modsView.Reload();
            return;
        }
        _modsView = null;
        _sectionPage = null;

        bool prevSuppress = UiKit.SuppressEntranceAnimations;
        UiKit.SuppressEntranceAnimations = preserveState;
        View screen;
        try
        {
            screen = _currentTab switch
            {
                0 => HomeView.Build(this, theme, _pendingAppUpdate, _featuredHighlight),
                1 => _modsView = new ModsView(this, theme),
                2 => _sectionPage = new DualScreenView(this, theme),
                3 => _sectionPage = new SavesAndLogsView(this, theme),
                4 => _sectionPage = new SettingsView(this, theme),
                _ => HomeView.Build(this, theme, _pendingAppUpdate, _featuredHighlight)
            };
        }
        finally
        {
            UiKit.SuppressEntranceAnimations = prevSuppress;
        }

        _activeScrollView = _sectionPage?.Pane ?? (screen as HomeView.Page)?.Scroll;
        var move = preserveState || _renderedTab < 0 || _renderedTab == _currentTab ? PageMove.None
            : _currentTab == 0 ? PageMove.Back : PageMove.Forward;
        _renderedTab = _currentTab;
        _contentHost.PageChanging(samePage: preserveState);
        UiMotion.SwapPage(_contentHost, screen, move);

        if (_modsView != null) return; // It looks after its own focus and scrolling.

        // Restore exact ScrollY & FocusKey BEFORE the first frame paints (ZERO flash or jump!)
        var scrollRef = _activeScrollView;
        var hostRef = _contentHost;
        var decorRef = Window?.DecorView;

        if (preserveState && scrollRef != null)
        {
            scrollRef.ViewTreeObserver?.AddOnPreDrawListener(
                new PreDrawScrollAndFocusRestorer(scrollRef, hostRef, savedScrollY, restingScrollY, savedFocusKey));
        }
        else if (_currentTab == 0 && scrollRef != null && !string.IsNullOrEmpty(savedFocusKey))
        {
            // Back from a page: home opens where it was left, instead of gliding there from the top.
            scrollRef.ViewTreeObserver?.AddOnPreDrawListener(
                new PreDrawScrollAndFocusRestorer(scrollRef, hostRef, PreDrawScrollAndFocusRestorer.AtFocus, 0, savedFocusKey));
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

                    var initial = UiKit.FindViewByFocusKey(hostRef, _currentTab == 0 ? "home:play" : _sectionPage?.OpenSectionKey)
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
        /// <summary>Scroll to where the focused view belongs.</summary>
        public const int AtFocus = -1;

        private readonly ScrollView _scroll;
        private readonly CursorHost _host;
        private readonly int _targetY, _restingY;
        private readonly string? _focusKey;

        public PreDrawScrollAndFocusRestorer(ScrollView scroll, CursorHost host, int targetY, int restingY, string? focusKey)
        {
            _scroll = scroll;
            _host = host;
            _targetY = targetY;
            _restingY = restingY;
            _focusKey = focusKey;
        }

        public bool OnPreDraw()
        {
            try
            {
                _scroll.ViewTreeObserver?.RemoveOnPreDrawListener(this);

                if (!string.IsNullOrEmpty(_focusKey))
                {
                    var target = UiKit.FindViewByFocusKey(_host, _focusKey);
                    if (target != null)
                        UiKit.FocusAndScrollIntoView(target, null);
                }
                if (_targetY == AtFocus)
                {
                    UiMotion.JumpTo(_scroll, UiMotion.RestingY(_scroll));
                    _host.PageReady();
                    return true;
                }

                // Also ends the glide that focusing just started. If the old page was still gliding, carry on with that.
                UiMotion.JumpTo(_scroll, _targetY);
                UiMotion.GlideTo(_scroll, _restingY);
                // Its button may be gone, for example after a setting hid it. Take the nearest one then.
                _host.PageReady();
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
                "Controller (best for handhelds)",
                "Buttons and sticks. Touch still works.",
                () => Pick("ControllerOnly", false),
                Highlight: true,
                Icon: UiIconKind.Gamepad),
            new ActionMenuOption(
                "Tap to move",
                "Tap where you want to walk, and tap things to use them.",
                () => Pick("TapToMove", false),
                Icon: UiIconKind.Play),
            new ActionMenuOption(
                "Tap and pad",
                "Tap to walk, with a stick and buttons on the screen as well.",
                () => Pick("Hybrid", true),
                Icon: UiIconKind.DualScreen),
            new ActionMenuOption(
                "On-screen pad",
                "A stick and buttons drawn on the screen.",
                () => Pick("VirtualJoypad", true),
                Icon: UiIconKind.Gamepad)
        };

        UiKit.ShowActionMenu(
            this,
            "How do you want to play?",
            "You can change this later in Settings, under Controls",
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
        // Fade to the black that the game's loading screen starts with, so the two run into each other.
        if (_shellRoot == null) StartActivity(intent);
        else UiMotion.LeaveForGame(_shellRoot, () => StartActivity(intent));
    }

    private void ComeBackFromGame()
    {
        if (!_launching) return;
        _launching = false;
        if (_shellRoot != null) UiMotion.ComeBackFromGame(_shellRoot);
    }

    // ==================== Artwork from SteamGridDB ====================

    public void OpenSteamGridDbModal()
    {
        var theme = ThemeService.Active;
        string activeKind = "heroes";
        LinearLayout? gridHost = null;
        TextView? statusTv = null;
        TextView? heroTab = null;
        TextView? logoTab = null;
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
                if (statusTv != null) statusTv.Text = "Add your free key above to see the artwork.";
                gridHost?.RemoveAllViews();
                return;
            }

            if (statusTv != null) statusTv.Text = kind == "heroes" ? "Looking for banners..." : "Looking for logos...";
            gridHost?.RemoveAllViews();

            try
            {
                var items = kind == "heroes"
                    ? await SteamGridDbService.FetchHeroesAsync(key, ct)
                    : await SteamGridDbService.FetchMarqueesAsync(key, ct);
                if (ct.IsCancellationRequested || gridHost == null) return;

                if (items.Count == 0)
                {
                    if (statusTv != null) statusTv.Text = "SteamGridDB has nothing to show here.";
                    return;
                }

                if (statusTv != null)
                    statusTv.Text = kind == "heroes" ? "Pick a banner to use it on the home screen." : "Pick a logo to use it on the home screen.";

                for (int i = 0; i < items.Count; i += 2)
                {
                    var row = UiKit.GridRow(this, bottomMarginDp: 10);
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
                        int tp = UiKit.Dp(this, 6);
                        tile.SetPadding(tp, tp, tp, tp);
                        UiKit.AttachInteractiveLift(tile, theme, elevatedSurface: true);
                        var tLp = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f);
                        if (c == 0) tLp.RightMargin = UiKit.Dp(this, 10);
                        tile.LayoutParameters = tLp;

                        // Logos are drawn to sit on a picture, and are often white, so they get a dark surface in any theme.
                        var imgFrame = new FrameLayout(this) { ClipToOutline = true };
                        imgFrame.Background = UiKit.RoundedBox(kind == "logos" ? Color.Argb(120, 0, 0, 0) : UiKit.Glass(theme, 0.08f), UiKit.Dp(this, UiKit.Corner));
                        var img = new ImageView(this);
                        img.SetScaleType(kind == "heroes" ? ImageView.ScaleType.CenterCrop : ImageView.ScaleType.CenterInside);
                        int imgPad = kind == "logos" ? UiKit.Dp(this, 14) : 0;
                        img.SetPadding(imgPad, imgPad, imgPad, imgPad);
                        imgFrame.AddView(img, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));
                        tile.AddView(imgFrame, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, UiKit.Dp(this, 124)));

                        var caption = UiKit.BodyText(this, theme,
                            string.IsNullOrEmpty(item.Author) ? $"{item.Width} × {item.Height}" : $"By {item.Author}", 11f, muted: true);
                        caption.SetSingleLine(true);
                        caption.Ellipsize = Android.Text.TextUtils.TruncateAt.End;
                        caption.SetPadding(UiKit.Dp(this, 6), UiKit.Dp(this, 6), UiKit.Dp(this, 6), UiKit.Dp(this, 2));
                        tile.AddView(caption);

                        tile.Click += async (_, _) =>
                        {
                            var (pDlg, _, _, _) = UiKit.ShowProgressModal(this, "Saving artwork", kind == "heroes" ? "Downloading the banner..." : "Downloading the logo...");
                            try
                            {
                                if (kind == "heroes")
                                    await SteamGridDbService.SaveHeroFromUrlAsync(item.Url);
                                else
                                    await SteamGridDbService.SaveMarqueeFromUrlAsync(item.Url);
                                pDlg.Dismiss();
                                ShowToast(kind == "heroes" ? "Banner changed." : "Logo changed.");
                                RefreshCurrentTab(preserveState: true);
                                RefreshLauncherSecondScreen();
                            }
                            catch (Exception ex)
                            {
                                pDlg.Dismiss();
                                UiKit.ShowMessageModal(this, "Couldn't download the artwork", ex.Message);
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
                if (statusTv != null) statusTv.Text = $"Couldn't load the artwork. {ex.Message}";
            }
        }

        var dlg = UiKit.ShowModal(
            this,
            "Banner and logo",
            "Artwork by the community at SteamGridDB",
            (body, modalDlg) =>
            {
                var metrics = Resources!.DisplayMetrics!;
                bool wide = metrics.WidthPixels > metrics.HeightPixels;

                LinearLayout ButtonRow(int topDp, int bottomDp)
                {
                    var row = new LinearLayout(this) { Orientation = Orientation.Horizontal };
                    row.SetGravity(GravityFlags.CenterVertical);
                    row.SetClipChildren(false);
                    row.SetClipToPadding(false);
                    row.LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent)
                    {
                        TopMargin = UiKit.Dp(this, topDp),
                        BottomMargin = UiKit.Dp(this, bottomDp)
                    };
                    return row;
                }

                LinearLayout.LayoutParams Beside(int leftDp) => new(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent) { LeftMargin = UiKit.Dp(this, leftDp) };

                // The key and its buttons share a line, to leave the room to the artwork. A tall screen is too narrow for that.
                var keyRow = ButtonRow(0, wide ? 12 : 8);
                tokenEt = UiKit.InputBox(this, theme, "Your free SteamGridDB key", ApiKeyStore.SteamGridDb, password: true);
                keyRow.AddView(tokenEt, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
                body.AddView(keyRow);
                var keyButtons = keyRow;
                if (!wide)
                {
                    keyButtons = ButtonRow(0, 8);
                    body.AddView(keyButtons);
                }

                keyButtons.AddView(UiKit.SecondaryButton(this, theme, "Save key", () =>
                {
                    bool saved = ApiKeyStore.Save(steamGridDb: (tokenEt.Text ?? "").Trim());
                    ConfigManager.Current.SteamGridDbGameId = 0;
                    ConfigManager.Save();
                    ShowToast(saved ? "Key saved." : "The key works now, but couldn't be saved for next time.");
                    _ = LoadArtworkGridAsync(activeKind);
                }), Beside(wide ? 10 : 0));
                keyButtons.AddView(UiKit.SecondaryButton(this, theme, "Get a key", () => OpenExternalUrl("https://www.steamgriddb.com/profile/preferences/api")), Beside(8));

                var tabRow = ButtonRow(0, 4);
                void OpenTab(string kind)
                {
                    activeKind = kind;
                    if (heroTab != null) UiKit.StyleTab(heroTab, theme, kind == "heroes");
                    if (logoTab != null) UiKit.StyleTab(logoTab, theme, kind == "logos");
                    _ = LoadArtworkGridAsync(kind);
                }

                heroTab = UiKit.Tab(this, theme, "Banners", true, () => OpenTab("heroes"), "art:tab_banners");
                logoTab = UiKit.Tab(this, theme, "Logos", false, () => OpenTab("logos"), "art:tab_logos");
                tabRow.AddView(heroTab);
                tabRow.AddView(logoTab);
                tabRow.AddView(new View(this), new LinearLayout.LayoutParams(0, 1, 1f));
                tabRow.AddView(UiKit.SecondaryButton(this, theme, "Pick for me", async () =>
                {
                    var key = (tokenEt.Text ?? "").Trim();
                    if (string.IsNullOrEmpty(key)) { ShowToast("Add your SteamGridDB key first."); return; }
                    ApiKeyStore.Save(steamGridDb: key);
                    var (pDlg, _, _, _) = UiKit.ShowProgressModal(this, "Picking artwork", "Getting a banner and a logo...");
                    try
                    {
                        await SteamGridDbService.AutoScrapeBestAsync(key);
                        pDlg.Dismiss();
                        ShowToast("Banner and logo changed.");
                        RefreshCurrentTab(preserveState: true);
                        RefreshLauncherSecondScreen();
                    }
                    catch (Exception ex)
                    {
                        pDlg.Dismiss();
                        UiKit.ShowMessageModal(this, "Couldn't get the artwork", ex.Message);
                    }
                }));
                body.AddView(tabRow);

                statusTv = UiKit.BodyText(this, theme, "", 12f, muted: true);
                statusTv.SetPadding(UiKit.Dp(this, 16), 0, UiKit.Dp(this, 16), UiKit.Dp(this, 10));
                body.AddView(statusTv);

                gridHost = new LinearLayout(this) { Orientation = Orientation.Vertical };
                gridHost.SetClipChildren(false);
                gridHost.SetClipToPadding(false);
                body.AddView(gridHost);

                _ = LoadArtworkGridAsync("heroes");
            },
            new[]
            {
                new ModalAction("Use the original artwork", () =>
                {
                    SteamGridDbService.ClearArtwork();
                    ShowToast("The original artwork is back.");
                    RefreshCurrentTab(preserveState: true);
                    RefreshLauncherSecondScreen();
                }, Danger: true),
                new ModalAction("Done", () => { }, Primary: true)
            },
            maxWidthDp: 700);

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
                "Import from Cinderbox",
                "Copies your game files, saves or mods. Nothing changes in Cinderbox.",
                PromptImportFromCinderbox,
                Highlight: true,
                Icon: UiIconKind.Folder));
        }
        options.Add(new ActionMenuOption(
            "Download the game with Steam",
            "Sign in with a QR code or your password. You need to own the game on Steam.",
            () => OpenSteamGameDownloadFlow(),
            Highlight: !status.HasCinderboxData,
            Icon: UiIconKind.Download));
        options.Add(new ActionMenuOption(
            "Copy from a folder or microSD card",
            "If you already have the PC version on this device",
            PromptImportGameFilesFolder,
            Icon: UiIconKind.Folder));
        options.Add(new ActionMenuOption(
            "Install or repair the built-in mods",
            "SMAPI, which runs your mods, the controls and touch fixes, and the dual screen mod",
            () => RunCoreExtraction(force: true),
            Icon: UiIconKind.Refresh));

        UiKit.ShowActionMenu(this, "Set up Stardew Valley", "Valley Duo plays the PC version. Where should it come from?", options);
    }

    public async void RunCoreExtraction(bool force)
    {
        var (dlg, _, msgTv, _) = UiKit.ShowProgressModal(this, "Getting things ready", "Installing SMAPI and the built-in mods...");
        try
        {
            var prog = new Progress<string>(msg => RunOnUiThread(() => msgTv.Text = msg));
            await SetupService.EnsureCoreRuntimeExtractedAsync(this, prog, forceReinstall: force);
            dlg.Dismiss();
            ShowToast("SMAPI and the built-in mods are ready.");
            RefreshCurrentTab(preserveState: true);
        }
        catch (Exception ex)
        {
            dlg.Dismiss();
            UiKit.ShowMessageModal(this, "Couldn't install the built-in mods", ex.Message);
        }
    }

    public async void RunInstallEssentialPack()
    {
        var (dlg, _, _, _) = UiKit.ShowProgressModal(this, "Controls and touch fixes", "Installing CinderTap, LetMeRemap, UI Info Suite 2 Redux, SoManyMods and Essentials...");
        try
        {
            await Task.Run(() => SetupService.InstallBundledEssentialPack(Assets!));
            ConfigManager.Current.InstalledPackVersion = "pack-v11";
            ConfigManager.Save();
            dlg.Dismiss();
            ShowToast("Controls and touch fixes installed.");
            RefreshCurrentTab(preserveState: true);
        }
        catch (Exception ex)
        {
            dlg.Dismiss();
            UiKit.ShowMessageModal(this, "Couldn't install the controls", ex.Message);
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
            "Makes a copy. Nothing changes in Cinderbox.",
            (body, dlg) =>
            {
                var quickRow = new LinearLayout(this) { Orientation = Orientation.Horizontal, Focusable = false };
                quickRow.SetClipChildren(false);
                quickRow.SetClipToPadding(false);
                quickRow.SetPadding(UiKit.Dp(this, 14), 0, UiKit.Dp(this, 14), 0);

                if (AppPaths.HasCinderboxMods)
                {
                    quickRow.AddView(UiKit.SecondaryButton(this, theme, "Only mods", () =>
                    {
                        dlg.Dismiss();
                        RunCinderboxImportDirect(false, false, true, "Importing your mods");
                    }, icon: UiIconKind.Mods), new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent) { RightMargin = UiKit.Dp(this, 8) });
                }

                if (AppPaths.HasCinderboxSaves)
                {
                    quickRow.AddView(UiKit.SecondaryButton(this, theme, "Only saves", () =>
                    {
                        dlg.Dismiss();
                        RunCinderboxImportDirect(false, true, false, "Importing your saves");
                    }, icon: UiIconKind.Saves));
                }

                bool quick = quickRow.ChildCount > 0;
                if (quick)
                {
                    body.AddView(SettingRows.GroupTitle(this, theme, "Import one thing right away", first: true));
                    body.AddView(quickRow);
                }

                body.AddView(SettingRows.GroupTitle(this, theme, quick ? "Or choose what to import" : "Choose what to import", first: !quick));
                SettingRows.AddRows(body, theme,
                    UiKit.ToggleRow(this, theme, "Game files", "The PC version of Stardew Valley", impGame, v => impGame = v),
                    UiKit.ToggleRow(this, theme, "Saves", "Saves you already have in Valley Duo are never overwritten", impSaves, v => impSaves = v),
                    UiKit.ToggleRow(this, theme, "Mods", "Leaves out Stardual, because Valley Duo has its own dual screen mod", impMods, v => impMods = v));
            },
            new[]
            {
                new ModalAction("Cancel", () => { }),
                new ModalAction("Import", () =>
                {
                    if (!impGame && !impSaves && !impMods)
                    {
                        ShowToast("Choose at least one thing to import.");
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
            "Import your mods from Cinderbox?",
            "This copies the mods you use there. The mods you already have here stay, and Stardual is left out because Valley Duo has its own dual screen mod.",
            "Import mods",
            () => RunCinderboxImportDirect(false, false, true, "Importing your mods"));
    }

    public void PromptImportCinderboxSavesOnly()
    {
        UiKit.ShowConfirmModal(
            this,
            "Import your saves from Cinderbox?",
            "This copies the farms you have there. Saves you already have in Valley Duo are never overwritten.",
            "Import saves",
            () => RunCinderboxImportDirect(false, true, false, "Importing your saves"));
    }

    public async void RunCinderboxImportDirect(bool includeGameFiles, bool includeSaves, bool includeMods, string title)
    {
        var (dlg, _, msgTv, _) = UiKit.ShowProgressModal(this, title, "Copying the files...");
        try
        {
            var prog = new Progress<string>(m => RunOnUiThread(() => msgTv.Text = m));
            var keptSaves = await SetupService.ImportFromCinderboxAsync(includeGameFiles, includeSaves, includeMods, prog);
            dlg.Dismiss();
            if (keptSaves.Count > 0)
                UiKit.ShowMessageModal(this, "Import finished",
                    $"These saves were not copied, because Valley Duo already has a different save with the same name:\n\n{string.Join("\n", keptSaves)}\n\nYour Valley Duo saves were not changed.");
            else
                ShowToast("Import from Cinderbox finished.");
            RefreshCurrentTab(preserveState: true);
        }
        catch (Exception ex)
        {
            dlg.Dismiss();
            UiKit.ShowMessageModal(this, "Couldn't import the files", ex.Message);
        }
    }

    // ==================== Steam sign-in (QR code or password) ====================

    public void OpenSteamSignInDialog(Action? onSignedIn = null)
    {
        var theme = ThemeService.Active;
        CancellationTokenSource? qrCts = null;
        string latestQrUrl = "";
        Bitmap? currentQrBmp = null;

        TextView? qrTab = null;
        TextView? passTab = null;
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
                if (qrStatusTv != null) qrStatusTv.Text = "Connecting to Steam...";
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
                            qrStatusTv.Text = "Scan the code with the Steam app on your phone. If Steam is on this device, open it here instead.";
                    }),
                    msg => RunOnUiThread(() => { if (qrStatusTv != null) qrStatusTv.Text = msg; }),
                    ct);

                RunOnUiThread(() =>
                {
                    modalRef?.Dismiss();
                    ShowToast($"Signed in to Steam as {res.AccountName}.");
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
                    if (qrStatusTv != null) qrStatusTv.Text = $"Couldn't connect to Steam. {ex.Message}";
                    if (retryQrBtn != null) retryQrBtn.Visibility = ViewStates.Visible;
                });
            }
        }

        modalRef = UiKit.ShowModal(
            this,
            "Sign in to Steam",
            "To download the game and sync your saves",
            (body, dlg) =>
            {
                void SwitchMode(bool qr)
                {
                    if (qrPanel != null) qrPanel.Visibility = qr ? ViewStates.Visible : ViewStates.Gone;
                    if (passPanel != null) passPanel.Visibility = qr ? ViewStates.Gone : ViewStates.Visible;

                    if (qrTab != null) UiKit.StyleTab(qrTab, theme, qr);
                    if (passTab != null) UiKit.StyleTab(passTab, theme, !qr);

                    if (qr) _ = BeginQrFlowAsync();
                    else qrCts?.Cancel();
                }

                var seg = new LinearLayout(this) { Orientation = Orientation.Horizontal };
                seg.SetClipChildren(false);
                seg.SetClipToPadding(false);
                var sLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
                sLp.BottomMargin = UiKit.Dp(this, 14);
                seg.LayoutParameters = sLp;

                qrTab = UiKit.Tab(this, theme, "QR code", true, () => SwitchMode(true), "steam:tab_qr");
                passTab = UiKit.Tab(this, theme, "Password", false, () => SwitchMode(false), "steam:tab_password");
                seg.AddView(qrTab);
                seg.AddView(passTab);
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
                    qrSide.SetGravity(GravityFlags.Start);
                    qrSide.SetClipChildren(false);
                    qrSide.SetClipToPadding(false);
                    qrPanel.SetClipChildren(false);
                    qrPanel.SetClipToPadding(false);
                }

                var qrFrame = new FrameLayout(this) { ClipToOutline = true };
                qrFrame.Background = UiKit.RoundedBox(Color.White, UiKit.Dp(this, UiKit.Corner));
                int qPad = UiKit.Dp(this, 6);
                qrFrame.SetPadding(qPad, qPad, qPad, qPad);
                qrImage = new ImageView(this);
                qrImage.SetScaleType(ImageView.ScaleType.FitCenter);
                int qrSize = UiKit.Dp(this, sideBySide ? 168 : 196);
                qrFrame.AddView(qrImage, new FrameLayout.LayoutParams(qrSize, qrSize, GravityFlags.Center));
                var qfLp = new LinearLayout.LayoutParams(qrSize + qPad * 2, qrSize + qPad * 2);
                qfLp.BottomMargin = UiKit.Dp(this, 12);
                qrPanel.AddView(qrFrame, qfLp);
                if (sideBySide) qrPanel.AddView(qrSide, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f) { LeftMargin = UiKit.Dp(this, 22) });

                qrStatusTv = UiKit.BodyText(this, theme, "Connecting to Steam...", 13.5f);
                qrStatusTv.Gravity = sideBySide ? GravityFlags.Start : GravityFlags.CenterHorizontal;
                qrStatusTv.SetLineSpacing(0f, 1.2f);
                qrStatusTv.SetPadding(0, 0, 0, UiKit.Dp(this, 16));
                qrSide.AddView(qrStatusTv);

                var qrBtnRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
                qrBtnRow.SetClipChildren(false);
                qrBtnRow.SetClipToPadding(false);
                qrBtnRow.SetGravity(sideBySide ? GravityFlags.Start : GravityFlags.Center);

                openSteamBtn = UiKit.PrimaryButton(this, theme, "Open Steam", () =>
                {
                    if (!string.IsNullOrEmpty(latestQrUrl)) OpenExternalUrl(latestQrUrl);
                });
                openSteamBtn.Enabled = false;
                qrBtnRow.AddView(openSteamBtn);

                copyLinkBtn = UiKit.SecondaryButton(this, theme, "Copy link", () =>
                {
                    if (!string.IsNullOrEmpty(latestQrUrl))
                    {
                        CopyToClipboard("Steam sign-in link", latestQrUrl);
                        ShowToast("Link copied.");
                    }
                });
                copyLinkBtn.Enabled = false;
                var clLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent);
                clLp.LeftMargin = UiKit.Dp(this, 8);
                copyLinkBtn.LayoutParameters = clLp;
                qrBtnRow.AddView(copyLinkBtn);
                qrSide.AddView(qrBtnRow);

                retryQrBtn = UiKit.SecondaryButton(this, theme, "Try again", () => _ = BeginQrFlowAsync(), icon: UiIconKind.Refresh);
                retryQrBtn.Visibility = ViewStates.Gone;
                var rtLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent);
                rtLp.TopMargin = UiKit.Dp(this, 10);
                retryQrBtn.LayoutParameters = rtLp;
                qrSide.AddView(retryQrBtn);

                body.AddView(qrPanel);

                // Password Panel
                passPanel = new LinearLayout(this) { Orientation = Orientation.Vertical, Visibility = ViewStates.Gone };
                passPanel.AddView(UiKit.BodyText(this, theme,
                    "Steam may ask for a code next, or ask you to approve the sign-in in its app.", 13.5f));

                userEt = UiKit.InputBox(this, theme, "Steam username", ConfigManager.Current.SteamAccountName);
                var uLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
                uLp.TopMargin = UiKit.Dp(this, 10);
                userEt.LayoutParameters = uLp;
                passPanel.AddView(userEt);

                passEt = UiKit.InputBox(this, theme, "Password", "", password: true);
                var pLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
                pLp.TopMargin = UiKit.Dp(this, 8);
                passEt.LayoutParameters = pLp;
                passPanel.AddView(passEt);

                var signInBtn = UiKit.PrimaryButton(this, theme, "Sign in", async () =>
                {
                    var user = (userEt.Text ?? "").Trim();
                    var pass = passEt.Text ?? "";
                    if (string.IsNullOrEmpty(user) || string.IsNullOrEmpty(pass))
                    {
                        ShowToast("Enter your Steam username and password.");
                        return;
                    }

                    var cts = new CancellationTokenSource();
                    var (progDlg, _, msgTv, _) = UiKit.ShowProgressModal(this, "Signing in to Steam", "Connecting to Steam...", () => cts.Cancel());
                    try
                    {
                        var res = await SteamAuthService.SignInWithCredentialsAsync(
                            user, pass, PromptSteam2FaAsync,
                            msg => RunOnUiThread(() => msgTv.Text = msg),
                            cts.Token);
                        progDlg.Dismiss();
                        dlg.Dismiss();
                        ShowToast($"Signed in to Steam as {res.AccountName}.");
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
                        UiKit.ShowMessageModal(this, "Couldn't sign in to Steam", ex.Message);
                    }
                });
                var siLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
                siLp.TopMargin = UiKit.Dp(this, 14);
                signInBtn.LayoutParameters = siLp;
                passPanel.AddView(signInBtn);

                body.AddView(passPanel);

                SwitchMode(true);
            },
            maxWidthDp: 560);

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

        var (checkDlg, _, _, _) = UiKit.ShowProgressModal(this, "Stardew Valley on Steam", "Looking for the versions you can download...");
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
                b.Name == "public" ? "Latest version (recommended)" : b.Name,
                b.Name == "public" ? $"Version 1.6.15, build {b.BuildId}" : $"Build {b.BuildId}",
                () => StartSteamDepotDownload(b.Name, forceRedownload),
                Current: b.Name == "public"));

            UiKit.ShowActionMenu(this, "Which version do you want?", "If you are not sure, take the latest one", opts);
        }
        catch (Exception ex)
        {
            checkDlg.Dismiss();
            StartSteamDepotDownload("public", forceRedownload);
            ShowToast($"Couldn't look up other versions, so this is the latest one. {ex.Message}");
        }
    }

    private async void StartSteamDepotDownload(string branch, bool forceRedownload = false)
    {
        var cts = new CancellationTokenSource();
        string game = branch == "public" ? "Stardew Valley" : $"Stardew Valley ({branch})";
        AskForNotifications();
        KeepAliveService.AcquireDownloadHold(this, $"Downloading {game}...");
        Window?.AddFlags(WindowManagerFlags.KeepScreenOn);

        var (dlg, bar, msgTv, subTv) = UiKit.ShowProgressModal(
            this,
            forceRedownload ? $"Downloading {game} again" : $"Downloading {game}",
            "Connecting to Steam...",
            onCancel: () => cts.Cancel(),
            onScreenOff: EnterScreenOffMode);

        long lastNotifMs = 0;
        try
        {
            var svc = new SteamDownloadService();
            var prog = new Progress<SteamDownloadProgress>(st => RunOnUiThread(() =>
            {
                bar.Indeterminate = st.TotalBytes <= 0;
                UiMotion.SetProgress(bar, st.Percent);
                msgTv.Text = st.StatusMessage;
                if (st.TotalBytes > 0)
                {
                    double mbDone = st.DownloadedBytes / (1024.0 * 1024.0);
                    double mbTot = st.TotalBytes / (1024.0 * 1024.0);
                    string speedStr = st.SpeedBytesPerSec >= 1024 * 1024
                        ? $"{st.SpeedBytesPerSec / (1024.0 * 1024.0):F1} MB/s"
                        : st.SpeedBytesPerSec >= 1024
                            ? $"{st.SpeedBytesPerSec / 1024.0:F0} KB/s"
                            : "";
                    subTv.Text = $"{st.Percent}%, {mbDone:F0} of {mbTot:F0} MB, {(speedStr.Length > 0 ? speedStr + ", " : "")}{st.CompletedFiles} of {st.TotalFiles} files";

                    long now = SystemClock.UptimeMillis();
                    if (now - lastNotifMs >= 1500)
                    {
                        lastNotifMs = now;
                        KeepAliveService.StartOrUpdate(this, speedStr.Length > 0 ? $"Stardew Valley {st.Percent}% ({speedStr})" : $"Stardew Valley {st.Percent}%");
                    }
                }
            }));

            await svc.DownloadStardewValleyAsync(branch, prog, cts.Token, forceRedownload);
            dlg.Dismiss();
            ExitScreenOffMode();
            ShowToast("Stardew Valley is downloaded and checked.");
            RefreshCurrentTab(preserveState: true);
        }
        catch (System.OperationCanceledException)
        {
            dlg.Dismiss();
            ExitScreenOffMode();
            ShowToast("Download stopped. It continues from here next time.");
        }
        catch (Exception ex)
        {
            dlg.Dismiss();
            ExitScreenOffMode();
            UiKit.ShowMessageModal(this, "Couldn't download the game", ex.Message);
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
            "Copy from a folder or microSD card",
            null,
            (body, _) =>
            {
                var help = UiKit.BodyText(this, theme, "Type where the folder with the PC version is. It has a file called Stardew Valley.dll and a folder called Content in it.", 13.5f);
                help.SetLineSpacing(0f, 1.25f);
                body.AddView(help);
                et = UiKit.InputBox(this, theme, "/storage/emulated/0/Download/Stardew Valley", "/storage/emulated/0/Download/Stardew Valley");
                var eLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
                eLp.TopMargin = UiKit.Dp(this, 10);
                et.LayoutParameters = eLp;
                body.AddView(et);
            },
            new[]
            {
                new ModalAction("Cancel", () => { }),
                new ModalAction("Copy", async () =>
                {
                    var path = (et?.Text ?? "").Trim();
                    if (string.IsNullOrEmpty(path)) return;
                    var (dlg, _, msgTv, _) = UiKit.ShowProgressModal(this, "Copying the game", "Copying the files...");
                    try
                    {
                        var prog = new Progress<string>(m => RunOnUiThread(() => msgTv.Text = m));
                        await SetupService.ImportGameFilesFromFolderAsync(path, prog);
                        dlg.Dismiss();
                        ShowToast("The game files are copied.");
                        RefreshCurrentTab(preserveState: true);
                    }
                    catch (Exception ex)
                    {
                        dlg.Dismiss();
                        UiKit.ShowMessageModal(this, "Couldn't import the files", ex.Message);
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
                "Steam Guard",
                previousWrong ? "That code wasn't right. Try again." : "Steam wants to make sure it's you",
                (body, _) =>
                {
                    body.AddView(UiKit.BodyText(this, theme, promptMessage, 13f));
                    et = UiKit.InputBox(this, theme, "Code");
                    var eLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
                    eLp.TopMargin = UiKit.Dp(this, 10);
                    et.LayoutParameters = eLp;
                    body.AddView(et);
                },
                new[]
                {
                    new ModalAction("Cancel", () => tcs.TrySetCanceled()),
                    new ModalAction("Continue", () => tcs.TrySetResult((et?.Text ?? "").Trim()), Primary: true)
                },
                cancelable: false);
        });
        return tcs.Task;
    }

    // ==================== In-app updates ====================

    public async void CheckForAppUpdateInteractive()
    {
        var (dlg, _, _, _) = UiKit.ShowProgressModal(this, "Checking for updates", "Looking for a newer version...");
        try
        {
            var info = await AppUpdaterService.CheckAppUpdateAsync(this, ConfigManager.Current.IncludePrereleaseUpdates);
            dlg.Dismiss();
            if (!info.IsUpdateAvailable)
            {
                ShowToast($"Valley Duo {info.CurrentVersion} is the latest version.");
                return;
            }
            _pendingAppUpdate = info;
            PromptAndInstallAppUpdate(info);
        }
        catch (Exception ex)
        {
            dlg.Dismiss();
            ShowToast($"Couldn't check for updates. {ex.Message}");
        }
    }

    public void PromptAndInstallAppUpdate(ReleaseUpdateInfo info)
    {
        var theme = ThemeService.Active;
        string cleanNotes = FormatCleanReleaseNotes(info.Changelog);

        UiKit.ShowModal(
            this,
            "Update for Valley Duo",
            $"Version {info.LatestVersion}{(info.AssetSizeBytes > 0 ? $", {info.AssetSizeBytes / (1024.0 * 1024.0):F1} MB" : "")}. You have {info.CurrentVersion}.",
            (body, _) => AddReleaseNotes(body, theme, cleanNotes),
            new[]
            {
                new ModalAction("Later", () => { }),
                new ModalAction("Update", async () =>
                {
                    if (!AppUpdaterService.CanInstallPackages(this))
                    {
                        UiKit.ShowConfirmModal(
                            this,
                            "Allow Valley Duo to install updates",
                            "Android needs your permission for this. Turn on \"Allow from this source\", then come back and start the update again.",
                            "Open settings",
                            () => AppUpdaterService.RequestInstallPermission(this));
                        return;
                    }

                    var cts = new CancellationTokenSource();
                    var (dlDlg, bar, msgTv, subTv) = UiKit.ShowProgressModal(this, $"Updating to version {info.LatestVersion}", "Starting the download...", () => cts.Cancel());

                    try
                    {
                        var prog = new Progress<UpdateDownloadProgress>(p => RunOnUiThread(() =>
                        {
                            bar.Indeterminate = p.TotalBytes <= 1;
                            UiMotion.SetProgress(bar, p.Percent);
                            msgTv.Text = p.Stage;
                            if (p.TotalBytes > 1)
                            {
                                double mbDone = p.BytesDownloaded / (1024.0 * 1024.0);
                                double mbTot = p.TotalBytes / (1024.0 * 1024.0);
                                double mbps = p.SpeedBytesPerSec / (1024.0 * 1024.0);
                                subTv.Text = $"{p.Percent}%, {mbDone:F1} of {mbTot:F1} MB, {mbps:F1} MB/s";
                            }
                        }));

                        var verifiedApk = await AppUpdaterService.DownloadAndVerifyApkAsync(this, info, prog, cts.Token);

                        // Commit cleanly via Android's native PackageInstaller Session API (NEVER opens a file explorer!)
                        await AppUpdaterService.InstallApkViaSessionAsync(
                            this,
                            verifiedApk,
                            onStatus: s => RunOnUiThread(() => { bar.Indeterminate = true; msgTv.Text = s; }),
                            onError: err => RunOnUiThread(() => UiKit.ShowMessageModal(this, "Couldn't install the update", err)));

                        dlDlg.Dismiss();
                    }
                    catch (System.OperationCanceledException)
                    {
                        dlDlg.Dismiss();
                        ShowToast("Update cancelled.");
                    }
                    catch (Exception ex)
                    {
                        dlDlg.Dismiss();
                        UiKit.ShowMessageModal(this, "Couldn't update Valley Duo", ex.Message);
                    }
                }, Primary: true)
            },
            maxWidthDp: 540);
    }

    /// <summary>The notes under their own small titles. Nothing in them can take the focus.</summary>
    private void AddReleaseNotes(LinearLayout body, ValleyTheme theme, string notes)
    {
        foreach (var block in notes.Split("\n\n"))
        {
            var text = block.Trim();
            int end = text.IndexOf('\n');
            if (end > 0 && !text.StartsWith('•') && text[end + 1] == '•')
            {
                var title = UiKit.TitleText(this, theme, text[..end], 14f);
                title.SetPadding(0, UiKit.Dp(this, body.ChildCount > 0 ? 16 : 0), 0, UiKit.Dp(this, 4));
                body.AddView(title);
                text = text[(end + 1)..];
            }
            var tv = UiKit.BodyText(this, theme, text, 13.5f);
            tv.SetLineSpacing(0f, 1.32f);
            if (end < 0 && body.ChildCount > 0) tv.SetPadding(0, UiKit.Dp(this, 16), 0, 0);
            body.AddView(tv);
        }
    }

    private static string FormatCleanReleaseNotes(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return "There are no notes for this version.";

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
            ? "There are no notes for this version."
            : text;
    }

    public async void CheckAndUpdateSmapiInteractive()
    {
        var (dlg, _, _, _) = UiKit.ShowProgressModal(this, "Checking for updates", "Looking for a newer SMAPI...");
        try
        {
            var info = await AppUpdaterService.CheckSmapiUpdateAsync();
            dlg.Dismiss();
            if (!info.IsUpdateAvailable)
            {
                ShowToast($"SMAPI {info.CurrentVersion} is the latest version.");
                return;
            }
            UiKit.ShowConfirmModal(
                this,
                $"Update SMAPI to {info.LatestVersion}?",
                $"SMAPI runs your mods. You have version {info.CurrentVersion}.\n\n{FormatCleanReleaseNotes(info.Changelog)}",
                "Update",
                async () =>
                {
                    using var cts = new CancellationTokenSource();
                    var (dl, bar, msgTv, _) = UiKit.ShowProgressModal(this, "Updating SMAPI", "Starting the download...", () => cts.Cancel());
                    try
                    {
                        var prog = new Progress<UpdateDownloadProgress>(p => RunOnUiThread(() =>
                        {
                            bar.Indeterminate = p.Percent <= 0;
                            UiMotion.SetProgress(bar, p.Percent);
                            msgTv.Text = $"Downloading, {p.Percent}%";
                        }));
                        await SetupService.InstallSmapiFromOnlineAsync(info, prog, cts.Token);
                        dl.Dismiss();
                        ShowToast($"SMAPI is now version {info.LatestVersion}.");
                        RefreshCurrentTab(preserveState: true);
                    }
                    catch (System.OperationCanceledException) { dl.Dismiss(); ShowToast("SMAPI update cancelled."); }
                    catch (Exception ex) { dl.Dismiss(); UiKit.ShowMessageModal(this, "Couldn't update SMAPI", ex.Message); }
                });
        }
        catch (Exception ex) { dlg.Dismiss(); ShowToast($"Couldn't check for updates. {ex.Message}"); }
    }

    public async void CheckAndUpdateEssentialPackInteractive()
    {
        var (dlg, _, _, _) = UiKit.ShowProgressModal(this, "Checking for updates", "Looking for newer controls and touch fixes...");
        try
        {
            var info = await AppUpdaterService.CheckEssentialPackUpdateAsync();
            dlg.Dismiss();
            if (!info.IsUpdateAvailable)
            {
                ShowToast("Your controls and touch fixes are the latest version.");
                return;
            }
            UiKit.ShowConfirmModal(
                this,
                "Update the controls and touch fixes?",
                $"Version {info.LatestVersion.Replace("pack-v", "")} is out. You have {info.CurrentVersion.Replace("pack-v", "")}.\n\n{FormatCleanReleaseNotes(info.Changelog)}",
                "Update",
                async () =>
                {
                    using var cts = new CancellationTokenSource();
                    var (dl, bar, msgTv, _) = UiKit.ShowProgressModal(this, "Updating the controls", "Starting the download...", () => cts.Cancel());
                    try
                    {
                        var prog = new Progress<UpdateDownloadProgress>(p => RunOnUiThread(() =>
                        {
                            bar.Indeterminate = p.Percent <= 0;
                            UiMotion.SetProgress(bar, p.Percent);
                            msgTv.Text = $"Downloading, {p.Percent}%";
                        }));
                        await SetupService.InstallEssentialPackFromOnlineAsync(info, prog, cts.Token);
                        dl.Dismiss();
                        ShowToast("Controls and touch fixes updated.");
                        RefreshCurrentTab(preserveState: true);
                    }
                    catch (System.OperationCanceledException) { dl.Dismiss(); ShowToast("Update cancelled."); }
                    catch (Exception ex) { dl.Dismiss(); UiKit.ShowMessageModal(this, "Couldn't update the controls", ex.Message); }
                });
        }
        catch (Exception ex) { dlg.Dismiss(); ShowToast($"Couldn't check for updates. {ex.Message}"); }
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

            var (dlg, _, msgTv, _) = UiKit.ShowProgressModal(this, "Installing mods", uris.Count == 1 ? "Installing 1 file..." : $"Installing {uris.Count} files...");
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
                var installed = totalInstalled == 1 ? "Installed 1 mod" : $"Installed {totalInstalled} mods";
                if (problems.Count > 0)
                    UiKit.ShowMessageModal(this, totalInstalled > 0 ? installed : "Nothing was installed", string.Join("\n\n", problems));
                else
                    ShowToast($"{installed}.");
            }
            catch (Exception ex)
            {
                dlg.Dismiss();
                UiKit.ShowMessageModal(this, "Couldn't install the mods", ex.Message);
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
            ShowToast("There is no game log to share yet.");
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
            StartActivity(Intent.CreateChooser(intent, "Share the game log"));
        }
        catch (Exception ex) { ShowToast($"Couldn't share the log. {ex.Message}"); }
    }

    public void OpenExternalUrl(string url)
    {
        try { StartActivity(new Intent(Intent.ActionView, Android.Net.Uri.Parse(url))); }
        catch (Exception ex) { ShowToast($"Couldn't open the link. {ex.Message}"); }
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
            "Allow access to your files",
            null,
            (body, _) =>
            {
                var text = UiKit.BodyText(this, ThemeService.Active,
                    $"Valley Duo keeps the game, your mods and your saves in a folder called {AppPaths.RootFolderName} on this device, so you can always get to them yourself. Android needs your permission for that.",
                    13.5f);
                text.SetLineSpacing(0f, 1.25f);
                body.AddView(text);
            },
            new[]
            {
                new ModalAction("Allow", () =>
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
