using System;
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
using Android.Widget;
using AndroidX.AppCompat.App;
using AndroidX.Core.App;
using AndroidX.Core.Content;
using AndroidX.Core.View;
using ValleyDuo.Services;
using ValleyDuo.UI;
using AlertDialog = Android.App.AlertDialog;
using Orientation = Android.Widget.Orientation;
using Path = System.IO.Path;

namespace ValleyDuo;

[Activity(
    Name = "com.cordless.valleyduo.MainActivity",
    Label = "Valley Duo",
    MainLauncher = true,
    Exported = true,
    LaunchMode = LaunchMode.SingleTask,
    Theme = "@style/ValleyDuoTheme",
    ConfigurationChanges = ConfigChanges.Orientation
        | ConfigChanges.ScreenSize
        | ConfigChanges.SmallestScreenSize
        | ConfigChanges.ScreenLayout
        | ConfigChanges.Keyboard
        | ConfigChanges.KeyboardHidden
        | ConfigChanges.Navigation
        | ConfigChanges.UiMode
        | ConfigChanges.Density)]
public class MainActivity : AppCompatActivity
{
    private const int RequestStorageCode = 1001;
    private const int RequestPickModArchiveCode = 1002;

    private int _currentTab; // 0=Play, 1=Mods, 2=ValleyDuo, 3=Saves&Logs, 4=Settings
    private FrameLayout? _contentHost;
    private LinearLayout? _navContainer;
    private ReleaseUpdateInfo? _pendingAppUpdate;
    private FeaturedModHighlight? _featuredHighlight;
    private bool _bootstrapped;

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);

        ConfigManager.Load();
        RebuildShellUi();

        if (!HasStoragePermission())
        {
            PromptStoragePermission();
        }
        else
        {
            BootstrapOnStartupAsync();
        }
    }

    protected override void OnResume()
    {
        base.OnResume();
        if (HasStoragePermission() && !_bootstrapped)
            BootstrapOnStartupAsync();
    }

    public override void OnConfigurationChanged(Configuration newConfig)
    {
        base.OnConfigurationChanged(newConfig);
        RebuildShellUi();
    }

    private async void BootstrapOnStartupAsync()
    {
        if (_bootstrapped) return;
        _bootstrapped = true;

        try
        {
            AppPaths.EnsureDirectories();
            ThemeService.EnsureDefaultThemesExtracted();

            // Always ensure SMAPI, patch-deps, stubs, Essential Pack & bundled Valley Duo mod are extracted cleanly
            if (!AppPaths.HasValidSmapi || !AppPaths.HasBundledValleyDuoMod || !AppPaths.HasEssentialPack)
            {
                var prog = new Progress<string>(msg => ShowToast(msg));
                await SetupService.EnsureCoreRuntimeExtractedAsync(this, prog);
                RefreshCurrentTab();
            }

            // Fetch community mod highlight in background
            _ = Task.Run(async () =>
            {
                _featuredHighlight = await ModManagerService.FetchFeaturedHighlightAsync();
                RunOnUiThread(() => { if (_currentTab == 0) RefreshCurrentTab(); });
            });

            // Automatic non-blocking in-app update check on launch (1738cordless/StarDual)
            if (ConfigManager.Current.CheckAppUpdatesOnLaunch)
            {
                _ = Task.Run(async () =>
                {
                    var upd = await AppUpdaterService.CheckAppUpdateAsync(this, ConfigManager.Current.IncludePrereleaseUpdates);
                    if (upd.IsUpdateAvailable)
                    {
                        _pendingAppUpdate = upd;
                        RunOnUiThread(() => RefreshCurrentTab());
                    }
                });
            }
        }
        catch (Exception ex)
        {
            ShowToast($"Setup error: {ex.Message}");
        }
    }

    public void RebuildShellUi()
    {
        var theme = ThemeService.Active;
        bool isLandscape = Resources?.Configuration?.Orientation == Android.Content.Res.Orientation.Landscape;

        // Android 15/16 (Retroid Pocket Duo) enforced edge-to-edge safe insets & icon contrast
        if (Window != null)
        {
            WindowCompat.SetDecorFitsSystemWindows(Window, false);
            Window.SetStatusBarColor(Color.Transparent);
            Window.SetNavigationBarColor(Color.Transparent);
            var insetsCtrl = WindowCompat.GetInsetsController(Window, Window.DecorView);
            if (insetsCtrl != null)
            {
                insetsCtrl.AppearanceLightStatusBars = !theme.IsDark;
                insetsCtrl.AppearanceLightNavigationBars = !theme.IsDark;
            }
        }

        var outer = new LinearLayout(this)
        {
            Orientation = isLandscape ? Orientation.Horizontal : Orientation.Vertical
        };
        outer.SetBackgroundColor(theme.Parse(theme.Background));
        ViewCompat.SetOnApplyWindowInsetsListener(outer, new SafeInsetsListener());

        _contentHost = new FrameLayout(this);
        _contentHost.LayoutParameters = isLandscape
            ? new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.MatchParent, 1f)
            : new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, 0, 1f);

        _navContainer = BuildNavChrome(theme, isLandscape);

        if (isLandscape)
        {
            // Handheld / Landscape: Left vertical navigation rail + content
            outer.AddView(_navContainer);
            outer.AddView(_contentHost);
        }
        else
        {
            // Portrait Phone: Subtle top brand bar + content + bottom navigation bar
            outer.AddView(BuildPortraitHeader(theme));
            outer.AddView(_contentHost);
            outer.AddView(_navContainer);
        }

        SetContentView(outer);
        ViewCompat.RequestApplyInsets(outer);
        RefreshCurrentTab();
    }

    private sealed class SafeInsetsListener : Java.Lang.Object, IOnApplyWindowInsetsListener
    {
        public WindowInsetsCompat OnApplyWindowInsets(View v, WindowInsetsCompat insets)
        {
            var bars = insets.GetInsets(WindowInsetsCompat.Type.SystemBars() | WindowInsetsCompat.Type.DisplayCutout());
            if (bars != null)
                v.SetPadding(bars.Left, bars.Top, bars.Right, bars.Bottom);
            return insets;
        }
    }

    private LinearLayout BuildPortraitHeader(ValleyTheme theme)
    {
        var bar = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        bar.SetGravity(GravityFlags.CenterVertical);
        bar.SetBackgroundColor(theme.Parse(theme.NavBackground));
        bar.SetPadding(UiKit.Dp(this, 14), UiKit.Dp(this, 10), UiKit.Dp(this, 16), UiKit.Dp(this, 10));

        var logo = new ImageView(this);
        logo.SetImageResource(Resource.Mipmap.ic_launcher);
        var logoLp = new LinearLayout.LayoutParams(UiKit.Dp(this, 30), UiKit.Dp(this, 30));
        logoLp.RightMargin = UiKit.Dp(this, 10);
        logo.LayoutParameters = logoLp;
        bar.AddView(logo);

        var brand = UiKit.TitleText(this, theme, "VALLEY DUO", 16f);
        brand.SetTextColor(theme.Parse(theme.Primary));
        brand.LetterSpacing = 0.08f;
        brand.LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f);
        bar.AddView(brand);

        var ver = UiKit.BodyText(this, theme, $"v{AppUpdaterService.GetInstalledAppVersion(this)}", 11.5f, muted: true);
        bar.AddView(ver);
        return bar;
    }

    private LinearLayout BuildNavChrome(ValleyTheme theme, bool isLandscape)
    {
        var nav = new LinearLayout(this)
        {
            Orientation = isLandscape ? Orientation.Vertical : Orientation.Horizontal
        };
        nav.SetBackgroundColor(theme.Parse(theme.NavBackground));

        if (isLandscape)
        {
            nav.LayoutParameters = new LinearLayout.LayoutParams(UiKit.Dp(this, 196), ViewGroup.LayoutParams.MatchParent);
            nav.SetPadding(UiKit.Dp(this, 12), UiKit.Dp(this, 14), UiKit.Dp(this, 12), UiKit.Dp(this, 14));

            var brandRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
            brandRow.SetGravity(GravityFlags.CenterVertical);
            brandRow.SetPadding(UiKit.Dp(this, 4), 0, 0, UiKit.Dp(this, 14));

            var logo = new ImageView(this);
            logo.SetImageResource(Resource.Mipmap.ic_launcher);
            var logoLp = new LinearLayout.LayoutParams(UiKit.Dp(this, 36), UiKit.Dp(this, 36));
            logoLp.RightMargin = UiKit.Dp(this, 10);
            logo.LayoutParameters = logoLp;
            brandRow.AddView(logo);

            var brandCol = new LinearLayout(this) { Orientation = Orientation.Vertical };
            var brand = UiKit.TitleText(this, theme, "VALLEY DUO", 15f);
            brand.SetTextColor(theme.Parse(theme.Primary));
            brand.LetterSpacing = 0.06f;
            brandCol.AddView(brand);
            brandCol.AddView(UiKit.BodyText(this, theme, $"v{AppUpdaterService.GetInstalledAppVersion(this)}  •  SMAPI", 10.5f, muted: true));
            brandRow.AddView(brandCol);
            nav.AddView(brandRow);
        }
        else
        {
            nav.LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, UiKit.Dp(this, 60));
            nav.SetPadding(UiKit.Dp(this, 6), UiKit.Dp(this, 6), UiKit.Dp(this, 6), UiKit.Dp(this, 6));
        }

        var items = new[]
        {
            (0, "Play"),
            (1, "Mods"),
            (2, "Dual Screen"),
            (3, "Saves"),
            (4, "Settings")
        };

        foreach (var (index, label) in items)
        {
            bool active = _currentTab == index;
            var btn = new TextView(this)
            {
                Text = label,
                TextSize = isLandscape ? 14f : 12f,
                Gravity = isLandscape ? GravityFlags.CenterVertical | GravityFlags.Start : GravityFlags.Center,
                Clickable = true,
                Focusable = true
            };
            btn.SetTypeface(active ? Typeface.DefaultBold : Typeface.Default, active ? TypefaceStyle.Bold : TypefaceStyle.Normal);
            btn.SetTextColor(active ? theme.Parse(theme.PrimaryText) : theme.Parse(theme.TextSecondary));
            btn.Background = active
                ? UiKit.RoundedBox(theme.Parse(theme.Primary), UiKit.Dp(this, 10))
                : UiKit.RippleRoundedBox(Color.Transparent, Color.Argb(35, 223, 152, 65), UiKit.Dp(this, 10));

            if (isLandscape)
            {
                btn.SetPadding(UiKit.Dp(this, 14), UiKit.Dp(this, 12), UiKit.Dp(this, 14), UiKit.Dp(this, 12));
                var lp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
                lp.BottomMargin = UiKit.Dp(this, 6);
                btn.LayoutParameters = lp;
            }
            else
            {
                btn.SetPadding(UiKit.Dp(this, 4), UiKit.Dp(this, 8), UiKit.Dp(this, 4), UiKit.Dp(this, 8));
                btn.LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.MatchParent, 1f);
            }

            btn.Click += (_, _) => NavigateToTab(index);
            nav.AddView(btn);
        }

        return nav;
    }

    public void NavigateToTab(int tabIndex, bool openLogsSubTab = false)
    {
        _currentTab = tabIndex;
        if (tabIndex == 3) SavesAndLogsView.ShowingLogs = openLogsSubTab;
        RebuildShellUi();
    }

    public void RefreshCurrentTab()
    {
        if (_contentHost == null) return;
        var theme = ThemeService.Active;
        _contentHost.RemoveAllViews();

        View screen = _currentTab switch
        {
            0 => HomeView.Build(this, theme, _pendingAppUpdate, _featuredHighlight),
            1 => ModsView.Build(this, theme),
            2 => ValleyDuoHubView.Build(this, theme),
            3 => SavesAndLogsView.Build(this, theme),
            4 => SettingsView.Build(this, theme),
            _ => HomeView.Build(this, theme, _pendingAppUpdate, _featuredHighlight)
        };

        _contentHost.AddView(screen, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));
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
        if (useSmapi && !AppPaths.HasValidSmapi)
        {
            RunCoreExtraction(force: true);
            return;
        }

        ConfigManager.Current.LaunchWithSmapi = useSmapi;
        ConfigManager.Save();

        var intent = new Intent(this, typeof(GameActivity));
        intent.PutExtra(GameActivity.ExtraUseSmapi, useSmapi);
        StartActivity(intent);
    }

    // ==================== Guided Setup & Extraction ====================

    public void OpenSetupWizard()
    {
        var status = SetupService.Inspect();
        var options = new System.Collections.Generic.List<string>
        {
            "Download PC Stardew Valley via Steam (QR or Password)",
            "Import PC GameFiles from Local Folder / microSD",
            "Extract / Repair SMAPI + Essential Pack + Valley Duo Mod"
        };
        if (status.HasCinderboxData)
            options.Insert(0, "One-Tap Import GameFiles & Saves from Cinderbox");

        new AlertDialog.Builder(this)
            .SetTitle("Valley Duo Guided Setup")
            .SetItems(options.ToArray(), (_, e) =>
            {
                var chosen = options[e.Which];
                if (chosen.Contains("Cinderbox"))
                    PromptImportFromCinderbox();
                else if (chosen.Contains("Steam"))
                    OpenSteamGameDownloadFlow();
                else if (chosen.Contains("microSD"))
                    PromptImportGameFilesFolder();
                else
                    RunCoreExtraction(force: true);
            })
            .SetNegativeButton("Close", (_, _) => { })
            .Show();
    }

    public async void RunCoreExtraction(bool force)
    {
        var dlg = ShowProgressDialog("Preparing Valley Duo Runtime", "Extracting SMAPI, Essential Controls Pack & Valley Duo mod...");
        try
        {
            var prog = new Progress<string>(msg => RunOnUiThread(() => dlg.SetMessage(msg)));
            await SetupService.EnsureCoreRuntimeExtractedAsync(this, prog, forceReinstall: force);
            dlg.Dismiss();
            ShowToast("Runtime, Essential Pack, and Valley Duo mod ready!");
            RefreshCurrentTab();
        }
        catch (Exception ex)
        {
            dlg.Dismiss();
            ShowToast($"Extraction failed: {ex.Message}");
        }
    }

    public async void RunInstallEssentialPack()
    {
        var dlg = ShowProgressDialog("Essential Controls Pack", "Installing CinderTap, LetMeRemap, UI Info Suite 2 Redux, SoManyMods & Essentials...");
        try
        {
            await Task.Run(() => SetupService.InstallBundledEssentialPack(Assets!));
            ConfigManager.Current.InstalledPackVersion = "pack-v11";
            ConfigManager.Save();
            dlg.Dismiss();
            ShowToast("Essential Controls & Touch Fixes Pack installed!");
            RefreshCurrentTab();
        }
        catch (Exception ex)
        {
            dlg.Dismiss();
            ShowToast($"Install failed: {ex.Message}");
        }
    }

    public void PromptImportFromCinderbox()
    {
        bool[] checks = { true, true, false };
        string[] labels =
        {
            "PC Stardew Valley GameFiles",
            "Save Files (existing saves kept safe)",
            "Installed Mods (skips old Stardual)"
        };

        new AlertDialog.Builder(this)
            .SetTitle("Import from Cinderbox")
            .SetMultiChoiceItems(labels, checks, (_, e) => checks[e.Which] = e.IsChecked)
            .SetPositiveButton("Import", async (_, _) =>
            {
                var dlg = ShowProgressDialog("Importing from Cinderbox", "Copying selected files into /ValleyDuo/desktop/...");
                try
                {
                    var prog = new Progress<string>(m => RunOnUiThread(() => dlg.SetMessage(m)));
                    await SetupService.ImportFromCinderboxAsync(checks[0], checks[1], checks[2], prog);
                    dlg.Dismiss();
                    ShowToast("Import from Cinderbox complete!");
                    RefreshCurrentTab();
                }
                catch (Exception ex)
                {
                    dlg.Dismiss();
                    ShowToast($"Import failed: {ex.Message}");
                }
            })
            .SetNegativeButton("Cancel", (_, _) => { })
            .Show();
    }

    // ==================== Steam Sign-In (Credentials + One-Tap Steam App / QR) & Game Downloader ====================

    public void OpenSteamSignInDialog(Action? onSignedIn = null)
    {
        var methods = new[]
        {
            "Sign in with Steam App / QR Link (No Password Needed)",
            "Sign in with Steam Username & Password (2FA / Steam Guard)"
        };

        new AlertDialog.Builder(this)
            .SetTitle("Sign in to Steam")
            .SetItems(methods, (_, e) =>
            {
                if (e.Which == 0)
                    StartSteamQrSignIn(onSignedIn);
                else
                    OpenSteamPasswordSignInDialog(onSignedIn);
            })
            .SetNegativeButton("Cancel", (_, _) => { })
            .Show();
    }

    private async void StartSteamQrSignIn(Action? onSignedIn)
    {
        var theme = ThemeService.Active;
        var cts = new CancellationTokenSource();
        string latestUrl = "";

        var box = new LinearLayout(this) { Orientation = Orientation.Vertical };
        int p = UiKit.Dp(this, 18);
        box.SetPadding(p, p, p, p);

        var statusTv = UiKit.BodyText(this, theme, "Connecting to Steam...", 13f);
        box.AddView(statusTv);

        var openSteamBtn = UiKit.PrimaryButton(this, theme, "Open in Steam Mobile App", () =>
        {
            if (!string.IsNullOrEmpty(latestUrl))
                OpenExternalUrl(latestUrl);
        });
        openSteamBtn.Enabled = false;
        var bLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        bLp.TopMargin = UiKit.Dp(this, 14);
        openSteamBtn.LayoutParameters = bLp;
        box.AddView(openSteamBtn);

        var copyBtn = UiKit.SecondaryButton(this, theme, "Copy Sign-In Link", () =>
        {
            if (!string.IsNullOrEmpty(latestUrl))
            {
                CopyToClipboard("Steam Login Link", latestUrl);
                ShowToast("Steam sign-in link copied!");
            }
        });
        copyBtn.Enabled = false;
        var cLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        cLp.TopMargin = UiKit.Dp(this, 8);
        copyBtn.LayoutParameters = cLp;
        box.AddView(copyBtn);

        var dlg = new AlertDialog.Builder(this)
            .SetTitle("Steam App / QR Sign-In")
            .SetView(box)
            .SetCancelable(false)
            .SetNegativeButton("Cancel", (_, _) => cts.Cancel())
            .Show();

        try
        {
            var res = await SteamAuthService.SignInWithQrAsync(
                url => RunOnUiThread(() =>
                {
                    latestUrl = url;
                    openSteamBtn.Enabled = true;
                    copyBtn.Enabled = true;
                    statusTv.Text = "Tap 'Open in Steam Mobile App' below to approve sign-in on this device, or copy the link to approve from another phone/PC.";
                }),
                msg => RunOnUiThread(() => statusTv.Text = msg),
                cts.Token);

            dlg?.Dismiss();
            ShowToast($"Signed in to Steam as {res.AccountName}!");
            RefreshCurrentTab();
            onSignedIn?.Invoke();
        }
        catch (System.OperationCanceledException)
        {
            dlg?.Dismiss();
            ShowToast("Steam sign-in cancelled.");
        }
        catch (Exception ex)
        {
            dlg?.Dismiss();
            new AlertDialog.Builder(this)
                .SetTitle("Steam Sign-In Error")
                .SetMessage(ex.Message)
                .SetPositiveButton("OK", (_, _) => { })
                .Show();
        }
    }

    private void OpenSteamPasswordSignInDialog(Action? onSignedIn)
    {
        var theme = ThemeService.Active;
        var box = new LinearLayout(this) { Orientation = Orientation.Vertical };
        int p = UiKit.Dp(this, 18);
        box.SetPadding(p, p, p, p);

        box.AddView(UiKit.BodyText(this, theme,
            "Sign in with your Steam account (supports Steam Guard Email, Mobile Authenticator TOTP, and Steam App Approval).", 12.5f));

        var userEt = UiKit.InputBox(this, theme, "Steam Username", ConfigManager.Current.SteamAccountName);
        var uLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        uLp.TopMargin = UiKit.Dp(this, 10);
        userEt.LayoutParameters = uLp;
        box.AddView(userEt);

        var passEt = UiKit.InputBox(this, theme, "Steam Password", "", password: true);
        var pLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        pLp.TopMargin = UiKit.Dp(this, 8);
        passEt.LayoutParameters = pLp;
        box.AddView(passEt);

        new AlertDialog.Builder(this)
            .SetTitle("Steam Sign-In")
            .SetView(box)
            .SetPositiveButton("Sign In", async (_, _) =>
            {
                var user = (userEt.Text ?? "").Trim();
                var pass = passEt.Text ?? "";
                if (string.IsNullOrEmpty(user) || string.IsNullOrEmpty(pass))
                {
                    ShowToast("Enter both your Steam username and password.");
                    return;
                }

                var cts = new CancellationTokenSource();
                var dlg = new AlertDialog.Builder(this)
                    .SetTitle("Signing in to Steam")
                    .SetMessage("Connecting to Steam...")
                    .SetCancelable(false)
                    .SetNegativeButton("Cancel", (_, _) => cts.Cancel())
                    .Show();

                try
                {
                    var res = await SteamAuthService.SignInWithCredentialsAsync(
                        user, pass, PromptSteam2FaAsync,
                        msg => RunOnUiThread(() => dlg?.SetMessage(msg)),
                        cts.Token);
                    dlg?.Dismiss();
                    ShowToast($"Signed in to Steam as {res.AccountName}!");
                    RefreshCurrentTab();
                    onSignedIn?.Invoke();
                }
                catch (System.OperationCanceledException)
                {
                    dlg?.Dismiss();
                    ShowToast("Steam sign-in cancelled.");
                }
                catch (Exception ex)
                {
                    dlg?.Dismiss();
                    new AlertDialog.Builder(this)
                        .SetTitle("Steam Sign-In Error")
                        .SetMessage(ex.Message)
                        .SetPositiveButton("OK", (_, _) => { })
                        .Show();
                }
            })
            .SetNegativeButton("Cancel", (_, _) => { })
            .Show();
    }

    public async void OpenSteamGameDownloadFlow()
    {
        if (!SteamAuthService.IsSignedIn)
        {
            OpenSteamSignInDialog(onSignedIn: () => OpenSteamGameDownloadFlow());
            return;
        }

        var checkDlg = ShowProgressDialog("Steam — Stardew Valley", "Fetching available PC branches...");
        try
        {
            var svc = new SteamDownloadService();
            var branches = await svc.FetchBranchesAsync();
            checkDlg.Dismiss();

            if (branches.Count <= 1)
            {
                StartSteamDepotDownload(branches.Count == 1 ? branches[0].Name : "public");
                return;
            }

            var labels = branches.ConvertAll(b =>
                b.Name == "public"
                    ? $"public (Recommended — Latest 1.6.15, Build {b.BuildId})"
                    : $"{b.Name} (Build {b.BuildId})").ToArray();

            new AlertDialog.Builder(this)
                .SetTitle("Select Stardew Valley PC Branch")
                .SetItems(labels, (_, e) => StartSteamDepotDownload(branches[e.Which].Name))
                .SetNegativeButton("Cancel", (_, _) => { })
                .Show();
        }
        catch (Exception ex)
        {
            checkDlg.Dismiss();
            StartSteamDepotDownload("public");
            ShowToast($"Branch check fallback to public: {ex.Message}");
        }
    }

    private async void StartSteamDepotDownload(string branch)
    {
        var cts = new CancellationTokenSource();
        var (dlg, bar, msgTv, subTv) = ShowDeterminateProgressDialog($"Downloading Stardew Valley ({branch})", "Connecting to Steam CDN...", () => cts.Cancel());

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
                    double mbps = st.SpeedBytesPerSec / (1024.0 * 1024.0);
                    subTv.Text = $"{st.Percent}%  •  {mbDone:F1} / {mbTot:F1} MB  •  {mbps:F1} MB/s";
                }
            }));

            await svc.DownloadStardewValleyAsync(branch, prog, cts.Token);
            dlg.Dismiss();
            ShowToast("Stardew Valley PC files downloaded & verified!");
            RefreshCurrentTab();
        }
        catch (System.OperationCanceledException)
        {
            dlg.Dismiss();
            ShowToast("Steam download cancelled (partial progress saved for resume).");
        }
        catch (Exception ex)
        {
            dlg.Dismiss();
            new AlertDialog.Builder(this)
                .SetTitle("Steam Download Error")
                .SetMessage(ex.Message)
                .SetPositiveButton("OK", (_, _) => { })
                .Show();
        }
    }

    public void PromptImportGameFilesFolder()
    {
        var theme = ThemeService.Active;
        var box = new LinearLayout(this) { Orientation = Orientation.Vertical };
        int p = UiKit.Dp(this, 18);
        box.SetPadding(p, p, p, p);
        box.AddView(UiKit.BodyText(this, theme,
            "Enter the folder path containing PC Stardew Valley ('Stardew Valley.dll' and 'Content/' folder) — e.g. on internal storage or microSD:", 12.5f));
        var et = UiKit.InputBox(this, theme, "/storage/emulated/0/Download/Stardew Valley", "/storage/emulated/0/Download/Stardew Valley");
        var eLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        eLp.TopMargin = UiKit.Dp(this, 10);
        et.LayoutParameters = eLp;
        box.AddView(et);

        new AlertDialog.Builder(this)
            .SetTitle("Import PC GameFiles Folder")
            .SetView(box)
            .SetPositiveButton("Import", async (_, _) =>
            {
                var path = (et.Text ?? "").Trim();
                if (string.IsNullOrEmpty(path)) return;
                var dlg = ShowProgressDialog("Importing GameFiles", "Copying PC Stardew Valley files...");
                try
                {
                    var prog = new Progress<string>(m => RunOnUiThread(() => dlg.SetMessage(m)));
                    await SetupService.ImportGameFilesFromFolderAsync(path, prog);
                    dlg.Dismiss();
                    ShowToast("PC Stardew Valley files imported!");
                    RefreshCurrentTab();
                }
                catch (Exception ex)
                {
                    dlg.Dismiss();
                    ShowToast($"Import failed: {ex.Message}");
                }
            })
            .SetNegativeButton("Cancel", (_, _) => { })
            .Show();
    }

    private (AlertDialog Dialog, ProgressBar Bar, TextView Message, TextView SubText) ShowDeterminateProgressDialog(
        string title,
        string initialMessage,
        Action onCancel)
    {
        var theme = ThemeService.Active;
        var box = new LinearLayout(this) { Orientation = Orientation.Vertical };
        int p = UiKit.Dp(this, 20);
        box.SetPadding(p, UiKit.Dp(this, 14), p, UiKit.Dp(this, 10));

        var msgTv = UiKit.BodyText(this, theme, initialMessage, 13.5f);
        box.AddView(msgTv);

        var bar = new ProgressBar(this, null, Android.Resource.Attribute.ProgressBarStyleHorizontal)
        {
            Max = 100,
            Progress = 0,
            Indeterminate = true
        };
        var bLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        bLp.TopMargin = UiKit.Dp(this, 12);
        bar.LayoutParameters = bLp;
        box.AddView(bar);

        var subTv = UiKit.BodyText(this, theme, "", 12f, muted: true);
        subTv.SetPadding(0, UiKit.Dp(this, 6), 0, 0);
        box.AddView(subTv);

        var dlg = new AlertDialog.Builder(this)
            .SetTitle(title)
            .SetView(box)
            .SetCancelable(false)
            .SetNegativeButton("Cancel", (_, _) => onCancel())
            .Show()!;
        return (dlg, bar, msgTv, subTv);
    }

    private Task<string> PromptSteam2FaAsync(string promptMessage, bool previousWrong)
    {
        var tcs = new TaskCompletionSource<string>();
        RunOnUiThread(() =>
        {
            var theme = ThemeService.Active;
            var box = new LinearLayout(this) { Orientation = Orientation.Vertical };
            int p = UiKit.Dp(this, 18);
            box.SetPadding(p, p, p, p);
            box.AddView(UiKit.BodyText(this, theme, (previousWrong ? "Previous code was incorrect.\n" : "") + promptMessage, 13f));
            var et = UiKit.InputBox(this, theme, "Enter Steam Guard code...");
            box.AddView(et);

            new AlertDialog.Builder(this)
                .SetTitle("Steam Guard 2FA")
                .SetView(box)
                .SetCancelable(false)
                .SetPositiveButton("Submit", (_, _) => tcs.TrySetResult((et.Text ?? "").Trim()))
                .SetNegativeButton("Cancel", (_, _) => tcs.TrySetCanceled())
                .Show();
        });
        return tcs.Task;
    }

    // ==================== In-App Updater (1738cordless/StarDual + SMAPI + Pack) ====================

    public async void CheckForAppUpdateInteractive()
    {
        var dlg = ShowProgressDialog("Checking for Updates", $"Checking github.com/{AppUpdaterService.AppRepoOwner}/{AppUpdaterService.AppRepoName}...");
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
        string body = string.IsNullOrWhiteSpace(info.Changelog) ? "Bug fixes and improvements." : info.Changelog;
        if (body.Length > 800) body = body.Substring(0, 800) + "...";

        new AlertDialog.Builder(this)
            .SetTitle($"Update Available: Valley Duo v{info.LatestVersion}")
            .SetMessage($"Current: v{info.CurrentVersion}\nSize: {info.AssetSizeBytes / (1024.0 * 1024.0):F1} MB\n\n{body}")
            .SetPositiveButton("Download & Install", async (_, _) =>
            {
                if (!AppUpdaterService.CanInstallPackages(this))
                {
                    new AlertDialog.Builder(this)
                        .SetTitle("Allow App Installs")
                        .SetMessage("Android requires permission to install updates from Valley Duo. Enable 'Allow from this source' and return to install.")
                        .SetPositiveButton("Open Setting", (_, _) => AppUpdaterService.RequestInstallPermission(this))
                        .SetNegativeButton("Cancel", (_, _) => { })
                        .Show();
                    return;
                }

                var cts = new CancellationTokenSource();
                var (dlDlg, bar, msgTv, subTv) = ShowDeterminateProgressDialog($"Updating to v{info.LatestVersion}", "Starting download...", () => cts.Cancel());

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
                    dlDlg.Dismiss();
                    AppUpdaterService.LaunchApkInstaller(this, verifiedApk);
                }
                catch (System.OperationCanceledException)
                {
                    dlDlg.Dismiss();
                    ShowToast("Update download cancelled.");
                }
                catch (Exception ex)
                {
                    dlDlg.Dismiss();
                    new AlertDialog.Builder(this)
                        .SetTitle("Update Error")
                        .SetMessage(ex.Message)
                        .SetPositiveButton("OK", (_, _) => { })
                        .Show();
                }
            })
            .SetNegativeButton("Later", (_, _) => { })
            .Show();
    }

    public async void CheckAndUpdateSmapiInteractive()
    {
        var dlg = ShowProgressDialog("Checking SMAPI", "Checking Ekyso/SMAPI-For-Cinderbox...");
        try
        {
            var info = await AppUpdaterService.CheckSmapiUpdateAsync();
            dlg.Dismiss();
            if (!info.IsUpdateAvailable)
            {
                ShowToast($"SMAPI v{info.CurrentVersion} is already up to date!");
                return;
            }
            new AlertDialog.Builder(this)
                .SetTitle($"Update SMAPI to v{info.LatestVersion}?")
                .SetMessage($"Current: v{info.CurrentVersion}\n\n{info.Changelog}")
                .SetPositiveButton("Update SMAPI", async (_, _) =>
                {
                    var dl = ShowProgressDialog("Updating SMAPI", "Downloading smapi-internal.zip...");
                    try
                    {
                        var prog = new Progress<UpdateDownloadProgress>(p => RunOnUiThread(() => dl.SetMessage($"Downloading SMAPI... {p.Percent}%")));
                        await SetupService.InstallSmapiFromOnlineAsync(info, prog);
                        dl.Dismiss();
                        ShowToast($"SMAPI updated to v{info.LatestVersion}!");
                        RefreshCurrentTab();
                    }
                    catch (Exception ex) { dl.Dismiss(); ShowToast($"SMAPI update failed: {ex.Message}"); }
                })
                .SetNegativeButton("Cancel", (_, _) => { })
                .Show();
        }
        catch (Exception ex) { dlg.Dismiss(); ShowToast($"Check failed: {ex.Message}"); }
    }

    public async void CheckAndUpdateEssentialPackInteractive()
    {
        var dlg = ShowProgressDialog("Checking Essential Pack", "Checking Ekyso/cinderbox-essentials...");
        try
        {
            var info = await AppUpdaterService.CheckEssentialPackUpdateAsync();
            dlg.Dismiss();
            if (!info.IsUpdateAvailable)
            {
                ShowToast($"Essential Controls Pack ({info.CurrentVersion}) is up to date!");
                return;
            }
            new AlertDialog.Builder(this)
                .SetTitle($"Update Essential Pack to {info.LatestVersion}?")
                .SetMessage($"Current: {info.CurrentVersion}\n\n{info.Changelog}")
                .SetPositiveButton("Update Pack", async (_, _) =>
                {
                    var dl = ShowProgressDialog("Updating Essential Pack", "Downloading cinderbox-pack.zip...");
                    try
                    {
                        var prog = new Progress<UpdateDownloadProgress>(p => RunOnUiThread(() => dl.SetMessage($"Downloading Essential Pack... {p.Percent}%")));
                        await SetupService.InstallEssentialPackFromOnlineAsync(info, prog);
                        dl.Dismiss();
                        ShowToast($"Essential Pack updated to {info.LatestVersion}!");
                        RefreshCurrentTab();
                    }
                    catch (Exception ex) { dl.Dismiss(); ShowToast($"Pack update failed: {ex.Message}"); }
                })
                .SetNegativeButton("Cancel", (_, _) => { })
                .Show();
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
            var uris = new System.Collections.Generic.List<Android.Net.Uri>();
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

            var dlg = ShowProgressDialog("Installing Mods", $"Installing {uris.Count} archive(s)...");
            try
            {
                int totalInstalled = 0;
                foreach (var uri in uris)
                {
                    var name = ResolveDisplayName(uri) ?? "mod.zip";
                    using var stream = ContentResolver?.OpenInputStream(uri);
                    if (stream == null) continue;
                    var prog = new Progress<string>(m => RunOnUiThread(() => dlg.SetMessage(m)));
                    var names = await ModManagerService.InstallModArchiveAsync(stream, name, prog);
                    totalInstalled += names.Count;
                }
                dlg.Dismiss();
                ShowToast($"Installed {totalInstalled} mod(s)!");
                RefreshCurrentTab();
            }
            catch (Exception ex)
            {
                dlg.Dismiss();
                ShowToast($"Mod install failed: {ex.Message}");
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

    private AlertDialog ShowProgressDialog(string title, string msg)
    {
        return new AlertDialog.Builder(this)
            .SetTitle(title)
            .SetMessage(msg)
            .SetCancelable(false)
            .Show()!;
    }

    private bool HasStoragePermission()
    {
        if (Build.VERSION.SdkInt >= BuildVersionCodes.R)
            return Android.OS.Environment.IsExternalStorageManager;
        return ContextCompat.CheckSelfPermission(this, Manifest.Permission.WriteExternalStorage) == Permission.Granted;
    }

    private void PromptStoragePermission()
    {
        new AlertDialog.Builder(this)
            .SetTitle("Storage Access Needed")
            .SetMessage($"Valley Duo stores Desktop Stardew Valley files, mods, and saves in /storage/emulated/0/{AppPaths.RootFolderName}/ so you can manage them easily even on Android 14+.")
            .SetCancelable(false)
            .SetPositiveButton("Grant Access", (_, _) =>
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
                else
                {
                    ActivityCompat.RequestPermissions(this,
                        new[] { Manifest.Permission.ReadExternalStorage, Manifest.Permission.WriteExternalStorage },
                        RequestStorageCode);
                }
            })
            .Show();
    }
}
