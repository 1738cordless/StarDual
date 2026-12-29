using System;
using Android.App;
using Android.Content;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.Hardware.Display;
using Android.Views;
using Android.Widget;
using ValleyDuo.Services;

namespace ValleyDuo.UI;

/// <summary>
/// Calm, minimal, OLED-friendly companion display for the secondary screen (Display 2)
/// while browsing the Valley Duo launcher UI. Automatically yields & dismisses before
/// launching Stardew Valley so the bundled ValleyDuo dual-screen mod takes over seamlessly.
/// </summary>
public sealed class LauncherSecondScreen
{
    private readonly Activity _activity;
    private Presentation? _presentation;
    private TextView? _sectionText;
    private TextView? _telemetryText;
    private ImageView? _backdropImg;
    private ImageView? _marqueeImg;
    private LinearLayout? _fallbackBrand;
    private View? _rootBg;
    private View? _contentLayer;
    private bool _blackout;
    private string _lastSection = "Home";

    public LauncherSecondScreen(Activity activity)
    {
        _activity = activity;
    }

    /// <summary>Turns Display 2 100% pure #000000 black (OLED pixels off) while downloads/builds continue.</summary>
    public void SetBlackout(bool enabled)
    {
        _blackout = enabled;
        _activity.RunOnUiThread(() =>
        {
            if (enabled)
            {
                // Ensure presentation exists on Display 2 so Display 2 actually turns pure black!
                if (_presentation == null || !_presentation.IsShowing)
                {
                    var display = FindSecondaryDisplay();
                    if (display != null)
                    {
                        try
                        {
                            var pres = new Presentation(_activity, display);
                            pres.Window?.AddFlags(WindowManagerFlags.NotFocusable);
                            pres.Window?.AddFlags(WindowManagerFlags.Fullscreen);
                            pres.SetContentView(BuildCompanionView(pres.Context!));
                            pres.Window?.SetLayout(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent);
                            pres.Show();
                            _presentation = pres;
                        }
                        catch { }
                    }
                }
                if (_rootBg != null) _rootBg.SetBackgroundColor(Color.Black);
                if (_contentLayer != null) _contentLayer.Visibility = ViewStates.Gone;
                if (_presentation?.Window != null)
                {
                    var lp = _presentation.Window.Attributes;
                    if (lp != null)
                    {
                        lp.ScreenBrightness = 0.004f;
                        _presentation.Window.Attributes = lp;
                    }
                }
            }
            else
            {
                if (_presentation?.Window != null)
                {
                    var lp = _presentation.Window.Attributes;
                    if (lp != null)
                    {
                        lp.ScreenBrightness = -1f; // restore system brightness
                        _presentation.Window.Attributes = lp;
                    }
                }
                if (_contentLayer != null) _contentLayer.Visibility = ViewStates.Visible;
                ShowOrRefresh(_lastSection);
            }
        });
    }

    public void ShowOrRefresh(string currentSectionLabel)
    {
        _lastSection = currentSectionLabel;
        if (_blackout) return;
        if (!ConfigManager.Current.EnableLauncherSecondScreen)
        {
            Dismiss();
            return;
        }

        _activity.RunOnUiThread(() =>
        {
            try
            {
                if (_activity.IsFinishing || _activity.IsDestroyed) return;

                if (_presentation == null || !_presentation.IsShowing)
                {
                    var display = FindSecondaryDisplay();
                    if (display == null) return;

                    var pres = new Presentation(_activity, display);
                    pres.Window?.AddFlags(WindowManagerFlags.NotFocusable);
                    pres.Window?.AddFlags(WindowManagerFlags.Fullscreen);
                    pres.SetContentView(BuildCompanionView(pres.Context!));
                    pres.Window?.SetLayout(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent);
                    pres.Show();
                    _presentation = pres;
                }

                UpdateContent(currentSectionLabel);
            }
            catch (Exception ex)
            {
                Android.Util.Log.Debug("ValleyDuo.SecondScreen", $"Launcher companion skipped: {ex.Message}");
            }
        });
    }

    public void Dismiss()
    {
        _activity.RunOnUiThread(() =>
        {
            try { _presentation?.Dismiss(); } catch { }
            _presentation = null;
            _sectionText = null;
            _telemetryText = null;
            _backdropImg = null;
            _marqueeImg = null;
            _fallbackBrand = null;
            _rootBg = null;
            _contentLayer = null;
        });
    }

    private void RefreshLast()
    {
        if (_presentation is { IsShowing: true }) ShowOrRefresh(_lastSection);
    }

    private Display? FindSecondaryDisplay()
    {
        var dm = _activity.GetSystemService(Context.DisplayService) as DisplayManager;
        if (dm == null) return null;

        int myDisplayId = -1;
        try { myDisplayId = _activity.Display?.DisplayId ?? -1; } catch { }

        var pres = dm.GetDisplays(DisplayManager.DisplayCategoryPresentation);
        if (pres != null)
        {
            foreach (var d in pres)
                if (d.DisplayId != myDisplayId) return d;
        }
        return null;
    }

    private View BuildCompanionView(Context ctx)
    {
        var theme = ThemeService.Active;
        var frame = new FrameLayout(ctx);
        frame.SetBackgroundColor(theme.IsDark ? Color.Black : theme.Parse(theme.Background));
        _rootBg = frame;

        var inner = new FrameLayout(ctx);
        _contentLayer = inner;
        frame.AddView(inner, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));

        // Ultra-subtle ambient backdrop (kept quiet at 20% opacity so OLED stays restful)
        _backdropImg = new ImageView(ctx) { Alpha = 0.20f };
        _backdropImg.SetScaleType(ImageView.ScaleType.CenterCrop);
        inner.AddView(_backdropImg, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));

        // Soft vignette overlay
        var scrim = new View(ctx);
        scrim.Background = new GradientDrawable(GradientDrawable.Orientation.TopBottom, new int[]
        {
            Color.Argb(170, 0, 0, 0),
            Color.Argb(120, 0, 0, 0),
            Color.Argb(225, 0, 0, 0)
        });
        inner.AddView(scrim, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));

        // Centered quiet marquee OR subtle pixel-art emblem
        var centerBox = new LinearLayout(ctx) { Orientation = Orientation.Vertical };
        centerBox.SetGravity(GravityFlags.Center);
        centerBox.SetPadding(UiKit.Dp(ctx, 40), UiKit.Dp(ctx, 24), UiKit.Dp(ctx, 40), UiKit.Dp(ctx, 44));

        _marqueeImg = new ImageView(ctx) { Visibility = ViewStates.Gone };
        _marqueeImg.SetScaleType(ImageView.ScaleType.CenterInside);
        var mLp = new LinearLayout.LayoutParams(UiKit.Dp(ctx, 280), UiKit.Dp(ctx, 96));
        centerBox.AddView(_marqueeImg, mLp);

        _fallbackBrand = new LinearLayout(ctx) { Orientation = Orientation.Vertical };
        _fallbackBrand.SetGravity(GravityFlags.Center);

        var icon = new ImageView(ctx);
        icon.SetImageResource(Resource.Mipmap.ic_launcher);
        var iLp = new LinearLayout.LayoutParams(UiKit.Dp(ctx, 56), UiKit.Dp(ctx, 56));
        iLp.BottomMargin = UiKit.Dp(ctx, 10);
        _fallbackBrand.AddView(icon, iLp);

        var wordmark = new TextView(ctx)
        {
            Text = "VALLEY DUO",
            TextSize = 16f,
            LetterSpacing = 0.16f,
            Gravity = GravityFlags.Center
        };
        wordmark.SetTextColor(theme.Parse(theme.Primary));
        wordmark.SetTypeface(Typeface.DefaultBold, TypefaceStyle.Bold);
        _fallbackBrand.AddView(wordmark);
        centerBox.AddView(_fallbackBrand);

        _sectionText = new TextView(ctx)
        {
            Text = "",
            TextSize = 12f,
            LetterSpacing = 0.08f,
            Gravity = GravityFlags.Center
        };
        _sectionText.SetTextColor(Color.ParseColor("#99EAE2D4"));
        _sectionText.SetPadding(0, UiKit.Dp(ctx, 10), 0, 0);
        centerBox.AddView(_sectionText);

        inner.AddView(centerBox, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));

        // Minimal calm bottom telemetry strip
        _telemetryText = new TextView(ctx)
        {
            TextSize = 11f,
            Gravity = GravityFlags.Center
        };
        _telemetryText.SetTextColor(Color.ParseColor("#88D4C9B8"));
        _telemetryText.SetPadding(UiKit.Dp(ctx, 16), UiKit.Dp(ctx, 12), UiKit.Dp(ctx, 16), UiKit.Dp(ctx, 14));
        var tLp = new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent, GravityFlags.Bottom);
        inner.AddView(_telemetryText, tLp);

        return frame;
    }

    private void UpdateContent(string currentSectionLabel)
    {
        var theme = ThemeService.Active;
        _rootBg?.SetBackgroundColor(theme.IsDark ? Color.Black : theme.Parse(theme.Background));

        var hero = SteamGridDbService.LoadHeroBitmap();
        if (_backdropImg != null)
        {
            if (hero != null)
            {
                _backdropImg.SetImageBitmap(hero);
                _backdropImg.Visibility = ViewStates.Visible;
            }
            else
            {
                _backdropImg.Visibility = ViewStates.Gone;
            }
        }

        var marquee = SteamGridDbService.LoadMarqueeBitmap();
        if (_marqueeImg != null && _fallbackBrand != null)
        {
            if (marquee != null)
            {
                _marqueeImg.SetImageBitmap(marquee);
                _marqueeImg.Visibility = ViewStates.Visible;
                _fallbackBrand.Visibility = ViewStates.Gone;
            }
            else
            {
                _marqueeImg.Visibility = ViewStates.Gone;
                _fallbackBrand.Visibility = ViewStates.Visible;
            }
        }

        if (_sectionText != null)
            _sectionText.Text = currentSectionLabel.ToUpperInvariant();

        if (_telemetryText != null)
        {
            var home = HomeSnapshot.Latest;
            HomeSnapshot.Refresh(RefreshLast);
            string steamTag = SteamAuthService.IsSignedIn ? $"Steam: {SteamAuthService.SignedInAccount}" : "Steam: Not Linked";
            _telemetryText.Text = $"SMAPI {ConfigManager.Current.InstalledSmapiVersion}   •   {home.ModsOn} Active Mods   •   {home.Farms} Saves   •   {steamTag}";
        }
    }
}
