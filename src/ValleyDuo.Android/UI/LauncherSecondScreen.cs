using System;
using Android.App;
using Android.Content;
using Android.Graphics;
using Android.Hardware.Display;
using Android.Views;
using Android.Widget;
using ValleyDuo.Services;

namespace ValleyDuo.UI;

/// <summary>
/// What the second screen shows while browsing the launcher: the player's own artwork, softly blurred.
/// It is dismissed before Stardew Valley starts, so the bundled dual-screen mod can take the screen over.
/// </summary>
public sealed class LauncherSecondScreen
{
    private readonly Activity _activity;
    private Presentation? _presentation;
    private ImageView? _artwork;
    private View? _rootBg;
    private View? _contentLayer;
    private bool _blackout;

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
                ShowOrRefresh();
            }
        });
    }

    public void ShowOrRefresh()
    {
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

                UpdateContent();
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
            _artwork = null;
            _rootBg = null;
            _contentLayer = null;
        });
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
        var frame = new FrameLayout(ctx);
        frame.SetBackgroundColor(Color.Black);
        _rootBg = frame;

        var inner = new FrameLayout(ctx);
        _contentLayer = inner;
        frame.AddView(inner, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));

        _artwork = new ImageView(ctx);
        _artwork.SetScaleType(ImageView.ScaleType.CenterCrop);
        // Dimmed a little so the main screen stays the brighter of the two.
        _artwork.SetColorFilter(Color.Argb(77, 0, 0, 0), PorterDuff.Mode.SrcAtop!);
        inner.AddView(_artwork, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));

        return frame;
    }

    private void UpdateContent() => _artwork?.SetImageDrawable(HomeArt.Soft(_activity));
}
