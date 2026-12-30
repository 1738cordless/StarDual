using System;
using Android.Content;
using Android.Graphics;
using Android.Graphics.Drawables;
using ValleyDuo.Services;

namespace ValleyDuo.UI;

/// <summary>
/// What every page sits on: the person's artwork, blurred, under a layer of the theme's background colour. The layer is
/// denser at the left and the bottom, where the text is, and lets the picture glow through at the top right.
/// </summary>
public sealed class Backdrop : Drawable
{
    private readonly Drawable _picture;
    private readonly Color _tint;
    private readonly float _thin, _dense;
    private readonly Paint _across = new(), _down = new();

    public Backdrop(Context ctx, ValleyTheme theme)
    {
        _picture = HomeArt.Blurred(ctx);
        _tint = theme.Parse(theme.Background);
        (_thin, _dense) = theme.IsDark ? (0.52f, 0.86f) : (0.74f, 0.93f);
    }

    protected override void OnBoundsChange(Rect bounds)
    {
        base.OnBoundsChange(bounds);
        if (bounds.IsEmpty) return;

        // Fill the screen without stretching, as the home screen does, so the picture doesn't move between pages.
        float w = bounds.Width(), h = bounds.Height();
        float scale = Math.Max(w / Math.Max(1, _picture.IntrinsicWidth), h / Math.Max(1, _picture.IntrinsicHeight));
        int pw = (int)MathF.Ceiling(_picture.IntrinsicWidth * scale), ph = (int)MathF.Ceiling(_picture.IntrinsicHeight * scale);
        int left = bounds.Left + (bounds.Width() - pw) / 2, top = bounds.Top + (bounds.Height() - ph) / 2;
        _picture.SetBounds(left, top, left + pw, top + ph);

        _across.SetShader(new LinearGradient(bounds.Left, 0, bounds.Right, 0,
            UiKit.WithAlpha(_tint, _dense), UiKit.WithAlpha(_tint, _thin), Shader.TileMode.Clamp!));
        _down.SetShader(new LinearGradient(0, bounds.Top + h * 0.25f, 0, bounds.Bottom,
            UiKit.WithAlpha(_tint, 0f), UiKit.WithAlpha(_tint, 0.6f), Shader.TileMode.Clamp!));
    }

    public override void Draw(Canvas canvas)
    {
        canvas.DrawColor(_tint);
        int saved = canvas.Save();
        canvas.ClipRect(Bounds);
        _picture.Draw(canvas);
        canvas.DrawRect(Bounds, _across);
        canvas.DrawRect(Bounds, _down);
        canvas.RestoreToCount(saved);
    }

    public override int Opacity => (int)Format.Opaque;
    public override void SetAlpha(int alpha) { }
    public override void SetColorFilter(ColorFilter? colorFilter) { }
}
