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
/// Clean, bold, pixel-balanced Lucide/SF-Symbols-inspired vector Canvas icons for Valley Duo.
/// Uniform stroke weights, optical centering, and crisp rounded joins at 120Hz OLED DPIs.
/// </summary>
public static class UiIcons
{
    public static Drawable Create(Context ctx, UiIconKind kind, Color color, int sizeDp = 20, float strokeDp = 2.0f)
    {
        int px = UiKit.Dp(ctx, sizeDp);
        float sw = Math.Max(2.2f, UiKit.Dp(ctx, strokeDp));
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
            var soft = Color.Argb((int)(_color.A * 0.24f * (_alpha / 255f)), _color.R, _color.G, _color.B);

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

            using var softFill = new Paint(PaintFlags.AntiAlias) { Color = soft };
            softFill.SetStyle(Paint.Style.Fill);

            canvas.Save();
            canvas.Translate(ox, oy);

            switch (_kind)
            {
                case UiIconKind.Play:
                {
                    using var p = new Path();
                    p.MoveTo(s * 0.30f, s * 0.20f);
                    p.LineTo(s * 0.80f, s * 0.50f);
                    p.LineTo(s * 0.30f, s * 0.80f);
                    p.Close();
                    canvas.DrawPath(p, fill);
                    canvas.DrawPath(p, stroke);
                    break;
                }
                case UiIconKind.Mods:
                {
                    // Clean 2x2 rounded tiles with subtle soft fill
                    float g = s * 0.14f;
                    float r = s * 0.09f;
                    float box = s * 0.30f;
                    var r1 = new RectF(g, g, g + box, g + box);
                    var r2 = new RectF(s - g - box, g, s - g, g + box);
                    var r3 = new RectF(g, s - g - box, g + box, s - g);
                    var r4 = new RectF(s - g - box, s - g - box, s - g, s - g);
                    canvas.DrawRoundRect(r1, r, r, softFill);
                    canvas.DrawRoundRect(r1, r, r, stroke);
                    canvas.DrawRoundRect(r2, r, r, stroke);
                    canvas.DrawRoundRect(r3, r, r, stroke);
                    canvas.DrawRoundRect(r4, r, r, fill);
                    break;
                }
                case UiIconKind.DualScreen:
                {
                    // Crisp paired dual-display clamshell icon
                    float r = s * 0.10f;
                    var top = new RectF(s * 0.14f, s * 0.13f, s * 0.86f, s * 0.48f);
                    var bot = new RectF(s * 0.20f, s * 0.58f, s * 0.80f, s * 0.87f);
                    canvas.DrawRoundRect(top, r, r, softFill);
                    canvas.DrawRoundRect(top, r, r, stroke);
                    canvas.DrawRoundRect(bot, r, r, stroke);
                    break;
                }
                case UiIconKind.Saves:
                {
                    using var p = new Path();
                    p.MoveTo(s * 0.28f, s * 0.72f);
                    p.LineTo(s * 0.74f, s * 0.72f);
                    p.CubicTo(s * 0.87f, s * 0.72f, s * 0.89f, s * 0.48f, s * 0.73f, s * 0.46f);
                    p.CubicTo(s * 0.71f, s * 0.25f, s * 0.42f, s * 0.22f, s * 0.36f, s * 0.41f);
                    p.CubicTo(s * 0.18f, s * 0.41f, s * 0.14f, s * 0.72f, s * 0.28f, s * 0.72f);
                    p.Close();
                    canvas.DrawPath(p, softFill);
                    canvas.DrawPath(p, stroke);
                    break;
                }
                case UiIconKind.Log:
                {
                    var box = new RectF(s * 0.15f, s * 0.16f, s * 0.85f, s * 0.84f);
                    canvas.DrawRoundRect(box, s * 0.12f, s * 0.12f, softFill);
                    canvas.DrawRoundRect(box, s * 0.12f, s * 0.12f, stroke);
                    canvas.DrawLine(s * 0.30f, s * 0.40f, s * 0.43f, s * 0.51f, stroke);
                    canvas.DrawLine(s * 0.43f, s * 0.51f, s * 0.30f, s * 0.62f, stroke);
                    canvas.DrawLine(s * 0.52f, s * 0.62f, s * 0.70f, s * 0.62f, stroke);
                    break;
                }
                case UiIconKind.Settings:
                {
                    // Clean precision settings sliders
                    canvas.DrawLine(s * 0.16f, s * 0.27f, s * 0.84f, s * 0.27f, stroke);
                    canvas.DrawLine(s * 0.16f, s * 0.50f, s * 0.84f, s * 0.50f, stroke);
                    canvas.DrawLine(s * 0.16f, s * 0.73f, s * 0.84f, s * 0.73f, stroke);
                    float kr = s * 0.095f;
                    canvas.DrawCircle(s * 0.35f, s * 0.27f, kr, fill);
                    canvas.DrawCircle(s * 0.66f, s * 0.50f, kr, fill);
                    canvas.DrawCircle(s * 0.44f, s * 0.73f, kr, fill);
                    break;
                }
                case UiIconKind.Artwork:
                {
                    var box = new RectF(s * 0.14f, s * 0.18f, s * 0.86f, s * 0.82f);
                    canvas.DrawRoundRect(box, s * 0.12f, s * 0.12f, softFill);
                    canvas.DrawRoundRect(box, s * 0.12f, s * 0.12f, stroke);
                    canvas.DrawCircle(s * 0.35f, s * 0.39f, s * 0.075f, fill);
                    using var p = new Path();
                    p.MoveTo(s * 0.20f, s * 0.74f);
                    p.LineTo(s * 0.44f, s * 0.52f);
                    p.LineTo(s * 0.59f, s * 0.64f);
                    p.LineTo(s * 0.72f, s * 0.49f);
                    p.LineTo(s * 0.82f, s * 0.74f);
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
                    canvas.DrawCircle(s * 0.44f, s * 0.44f, s * 0.24f, softFill);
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
                    canvas.DrawArc(rect, -60f, 285f, false, stroke);
                    canvas.DrawLine(s * 0.66f, s * 0.16f, s * 0.74f, s * 0.32f, stroke);
                    canvas.DrawLine(s * 0.74f, s * 0.32f, s * 0.58f, s * 0.34f, stroke);
                    break;
                }
                case UiIconKind.Close:
                {
                    canvas.DrawLine(s * 0.26f, s * 0.26f, s * 0.74f, s * 0.74f, stroke);
                    canvas.DrawLine(s * 0.74f, s * 0.26f, s * 0.26f, s * 0.74f, stroke);
                    break;
                }
                case UiIconKind.Gamepad:
                {
                    var body = new RectF(s * 0.13f, s * 0.27f, s * 0.87f, s * 0.73f);
                    canvas.DrawRoundRect(body, s * 0.20f, s * 0.20f, softFill);
                    canvas.DrawRoundRect(body, s * 0.20f, s * 0.20f, stroke);
                    canvas.DrawLine(s * 0.27f, s * 0.50f, s * 0.43f, s * 0.50f, stroke);
                    canvas.DrawLine(s * 0.35f, s * 0.42f, s * 0.35f, s * 0.58f, stroke);
                    canvas.DrawCircle(s * 0.63f, s * 0.46f, s * 0.05f, fill);
                    canvas.DrawCircle(s * 0.72f, s * 0.55f, s * 0.05f, fill);
                    break;
                }
                case UiIconKind.Folder:
                {
                    using var p = new Path();
                    p.MoveTo(s * 0.14f, s * 0.25f);
                    p.LineTo(s * 0.42f, s * 0.25f);
                    p.LineTo(s * 0.50f, s * 0.35f);
                    p.LineTo(s * 0.86f, s * 0.35f);
                    p.LineTo(s * 0.86f, s * 0.78f);
                    p.LineTo(s * 0.14f, s * 0.78f);
                    p.Close();
                    canvas.DrawPath(p, softFill);
                    canvas.DrawPath(p, stroke);
                    break;
                }
                case UiIconKind.SplitStar:
                case UiIconKind.Sparkle:
                {
                    using var p = new Path();
                    float cx = s * 0.5f, cy = s * 0.52f;
                    float oR = s * 0.36f, iR = oR * 0.44f;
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
