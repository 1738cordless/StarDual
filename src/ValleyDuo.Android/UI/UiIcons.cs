using System;
using Android.Content;
using Android.Graphics;
using Android.Graphics.Drawables;
using Path = Android.Graphics.Path;

namespace ValleyDuo.UI;

public enum UiIconKind
{
    Play,
    Mods,
    DualScreen,
    Saves,
    Log,
    Settings,
    Artwork,
    Back,
    Plus,
    Search,
    Check,
    Refresh,
    Close,
    Gamepad,
    SplitStar,
    Sparkle,
    Folder
}

/// <summary>
/// Crisp, anti-aliased geometric Canvas Drawables for Valley Duo's console UI.
/// Eliminates inconsistent system glyphs/emojis and keeps every icon sharp at 120Hz OLED DPIs.
/// </summary>
public static class UiIcons
{
    public static Drawable Create(Context ctx, UiIconKind kind, Color color, int sizeDp = 20, float strokeDp = 1.9f)
    {
        int px = UiKit.Dp(ctx, sizeDp);
        float sw = Math.Max(2f, UiKit.Dp(ctx, strokeDp));
        var d = new VectorCanvasDrawable(kind, color, px, sw);
        d.SetBounds(0, 0, px, px);
        return d;
    }

    private sealed class VectorCanvasDrawable : Drawable
    {
        private readonly UiIconKind _kind;
        private readonly Color _color;
        private readonly int _sizePx;
        private readonly float _strokeWidth;
        private int _alpha = 255;

        public VectorCanvasDrawable(UiIconKind kind, Color color, int sizePx, float strokeWidth)
        {
            _kind = kind;
            _color = color;
            _sizePx = sizePx;
            _strokeWidth = strokeWidth;
        }

        public override int IntrinsicWidth => _sizePx;
        public override int IntrinsicHeight => _sizePx;
        public override int Opacity => (int)Format.Translucent;

        public override void SetAlpha(int alpha)
        {
            _alpha = alpha;
            InvalidateSelf();
        }

        public override void SetColorFilter(ColorFilter? colorFilter) { }

        public override void Draw(Canvas canvas)
        {
            var b = Bounds;
            float w = b.Width() > 0 ? b.Width() : _sizePx;
            float h = b.Height() > 0 ? b.Height() : _sizePx;
            float s = Math.Min(w, h);
            float ox = b.Left + (w - s) * 0.5f;
            float oy = b.Top + (h - s) * 0.5f;

            var c = Color.Argb((int)(_color.A * (_alpha / 255f)), _color.R, _color.G, _color.B);

            using var stroke = new Paint(PaintFlags.AntiAlias)
            {
                Color = c,
                StrokeWidth = _strokeWidth,
                StrokeCap = Paint.Cap.Round,
                StrokeJoin = Paint.Join.Round
            };
            stroke.SetStyle(Paint.Style.Stroke);

            using var fill = new Paint(PaintFlags.AntiAlias) { Color = c };
            fill.SetStyle(Paint.Style.Fill);

            canvas.Save();
            canvas.Translate(ox, oy);

            switch (_kind)
            {
                case UiIconKind.Play:
                {
                    using var p = new Path();
                    p.MoveTo(s * 0.28f, s * 0.18f);
                    p.LineTo(s * 0.82f, s * 0.50f);
                    p.LineTo(s * 0.28f, s * 0.82f);
                    p.Close();
                    canvas.DrawPath(p, fill);
                    break;
                }
                case UiIconKind.Mods:
                {
                    float g = s * 0.14f;
                    float r = s * 0.08f;
                    float box = s * 0.31f;
                    canvas.DrawRoundRect(new RectF(g, g, g + box, g + box), r, r, stroke);
                    canvas.DrawRoundRect(new RectF(s - g - box, g, s - g, g + box), r, r, stroke);
                    canvas.DrawRoundRect(new RectF(g, s - g - box, g + box, s - g), r, r, stroke);
                    canvas.DrawRoundRect(new RectF(s - g - box, s - g - box, s - g, s - g), r, r, fill);
                    break;
                }
                case UiIconKind.DualScreen:
                {
                    float r = s * 0.09f;
                    canvas.DrawRoundRect(new RectF(s * 0.14f, s * 0.14f, s * 0.86f, s * 0.48f), r, r, stroke);
                    canvas.DrawRoundRect(new RectF(s * 0.22f, s * 0.58f, s * 0.78f, s * 0.86f), r, r, stroke);
                    canvas.DrawLine(s * 0.42f, s * 0.53f, s * 0.58f, s * 0.53f, stroke);
                    break;
                }
                case UiIconKind.Saves:
                {
                    using var p = new Path();
                    p.MoveTo(s * 0.26f, s * 0.72f);
                    p.LineTo(s * 0.74f, s * 0.72f);
                    p.CubicTo(s * 0.86f, s * 0.72f, s * 0.88f, s * 0.50f, s * 0.74f, s * 0.48f);
                    p.CubicTo(s * 0.72f, s * 0.28f, s * 0.44f, s * 0.24f, s * 0.38f, s * 0.42f);
                    p.CubicTo(s * 0.20f, s * 0.42f, s * 0.14f, s * 0.72f, s * 0.26f, s * 0.72f);
                    canvas.DrawPath(p, stroke);
                    // Sync up/down subtle dot/arrow
                    canvas.DrawLine(s * 0.50f, s * 0.50f, s * 0.50f, s * 0.82f, stroke);
                    canvas.DrawLine(s * 0.40f, s * 0.72f, s * 0.50f, s * 0.83f, stroke);
                    canvas.DrawLine(s * 0.60f, s * 0.72f, s * 0.50f, s * 0.83f, stroke);
                    break;
                }
                case UiIconKind.Log:
                {
                    canvas.DrawRoundRect(new RectF(s * 0.15f, s * 0.16f, s * 0.85f, s * 0.84f), s * 0.10f, s * 0.10f, stroke);
                    canvas.DrawLine(s * 0.30f, s * 0.38f, s * 0.44f, s * 0.50f, stroke);
                    canvas.DrawLine(s * 0.44f, s * 0.50f, s * 0.30f, s * 0.62f, stroke);
                    canvas.DrawLine(s * 0.52f, s * 0.62f, s * 0.70f, s * 0.62f, stroke);
                    break;
                }
                case UiIconKind.Settings:
                {
                    // Clean 3 horizontal console sliders
                    canvas.DrawLine(s * 0.16f, s * 0.28f, s * 0.84f, s * 0.28f, stroke);
                    canvas.DrawLine(s * 0.16f, s * 0.50f, s * 0.84f, s * 0.50f, stroke);
                    canvas.DrawLine(s * 0.16f, s * 0.72f, s * 0.84f, s * 0.72f, stroke);
                    float kr = s * 0.085f;
                    canvas.DrawCircle(s * 0.36f, s * 0.28f, kr, fill);
                    canvas.DrawCircle(s * 0.64f, s * 0.50f, kr, fill);
                    canvas.DrawCircle(s * 0.44f, s * 0.72f, kr, fill);
                    break;
                }
                case UiIconKind.Artwork:
                {
                    canvas.DrawRoundRect(new RectF(s * 0.14f, s * 0.18f, s * 0.86f, s * 0.82f), s * 0.10f, s * 0.10f, stroke);
                    canvas.DrawCircle(s * 0.34f, s * 0.38f, s * 0.07f, fill);
                    using var p = new Path();
                    p.MoveTo(s * 0.18f, s * 0.74f);
                    p.LineTo(s * 0.42f, s * 0.52f);
                    p.LineTo(s * 0.58f, s * 0.64f);
                    p.LineTo(s * 0.72f, s * 0.48f);
                    p.LineTo(s * 0.84f, s * 0.74f);
                    canvas.DrawPath(p, stroke);
                    break;
                }
                case UiIconKind.Back:
                {
                    using var p = new Path();
                    p.MoveTo(s * 0.62f, s * 0.20f);
                    p.LineTo(s * 0.32f, s * 0.50f);
                    p.LineTo(s * 0.62f, s * 0.80f);
                    canvas.DrawPath(p, stroke);
                    break;
                }
                case UiIconKind.Plus:
                {
                    canvas.DrawLine(s * 0.50f, s * 0.20f, s * 0.50f, s * 0.80f, stroke);
                    canvas.DrawLine(s * 0.20f, s * 0.50f, s * 0.80f, s * 0.50f, stroke);
                    break;
                }
                case UiIconKind.Search:
                {
                    canvas.DrawCircle(s * 0.44f, s * 0.44f, s * 0.24f, stroke);
                    canvas.DrawLine(s * 0.62f, s * 0.62f, s * 0.82f, s * 0.82f, stroke);
                    break;
                }
                case UiIconKind.Check:
                {
                    using var p = new Path();
                    p.MoveTo(s * 0.20f, s * 0.52f);
                    p.LineTo(s * 0.42f, s * 0.74f);
                    p.LineTo(s * 0.82f, s * 0.28f);
                    canvas.DrawPath(p, stroke);
                    break;
                }
                case UiIconKind.Refresh:
                {
                    var rect = new RectF(s * 0.20f, s * 0.20f, s * 0.80f, s * 0.80f);
                    canvas.DrawArc(rect, -60f, 290f, false, stroke);
                    canvas.DrawLine(s * 0.66f, s * 0.16f, s * 0.74f, s * 0.32f, stroke);
                    canvas.DrawLine(s * 0.74f, s * 0.32f, s * 0.58f, s * 0.34f, stroke);
                    break;
                }
                case UiIconKind.Close:
                {
                    canvas.DrawLine(s * 0.24f, s * 0.24f, s * 0.76f, s * 0.76f, stroke);
                    canvas.DrawLine(s * 0.76f, s * 0.24f, s * 0.24f, s * 0.76f, stroke);
                    break;
                }
                case UiIconKind.Gamepad:
                {
                    canvas.DrawRoundRect(new RectF(s * 0.14f, s * 0.28f, s * 0.86f, s * 0.74f), s * 0.18f, s * 0.18f, stroke);
                    canvas.DrawLine(s * 0.28f, s * 0.51f, s * 0.44f, s * 0.51f, stroke);
                    canvas.DrawLine(s * 0.36f, s * 0.43f, s * 0.36f, s * 0.59f, stroke);
                    canvas.DrawCircle(s * 0.64f, s * 0.46f, s * 0.045f, fill);
                    canvas.DrawCircle(s * 0.72f, s * 0.56f, s * 0.045f, fill);
                    break;
                }
                case UiIconKind.Folder:
                {
                    using var p = new Path();
                    p.MoveTo(s * 0.14f, s * 0.26f);
                    p.LineTo(s * 0.42f, s * 0.26f);
                    p.LineTo(s * 0.50f, s * 0.36f);
                    p.LineTo(s * 0.86f, s * 0.36f);
                    p.LineTo(s * 0.86f, s * 0.78f);
                    p.LineTo(s * 0.14f, s * 0.78f);
                    p.Close();
                    canvas.DrawPath(p, stroke);
                    break;
                }
                case UiIconKind.SplitStar:
                case UiIconKind.Sparkle:
                {
                    using var p = new Path();
                    float cx = s * 0.5f, cy = s * 0.52f;
                    float oR = s * 0.38f, iR = oR * 0.44f;
                    for (int i = 0; i < 10; i++)
                    {
                        double ang = (-90.0 + i * 36.0) * Math.PI / 180.0;
                        float r = (i % 2 == 0) ? oR : iR;
                        float px = cx + (float)(r * Math.Cos(ang));
                        float py = cy + (float)(r * Math.Sin(ang));
                        if (i == 0) p.MoveTo(px, py); else p.LineTo(px, py);
                    }
                    p.Close();
                    canvas.DrawPath(p, fill);
                    break;
                }
            }

            canvas.Restore();
        }
    }
}
