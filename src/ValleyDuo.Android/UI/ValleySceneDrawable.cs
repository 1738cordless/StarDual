using System;
using Android.Graphics;
using Android.Graphics.Drawables;
using Path = Android.Graphics.Path;

namespace ValleyDuo.UI;

/// <summary>A quiet evening over rolling hills: the home banner until the person picks their own artwork.</summary>
public sealed class ValleySceneDrawable : Drawable
{
    private readonly bool _dark;

    public ValleySceneDrawable(bool dark) => _dark = dark;

    public override int Opacity => (int)Format.Opaque;
    public override void SetAlpha(int alpha) { }
    public override void SetColorFilter(ColorFilter? colorFilter) { }

    public override void Draw(Canvas canvas)
    {
        float w = Bounds.Width(), h = Bounds.Height();
        if (w <= 0 || h <= 0) return;
        using var paint = new Paint(PaintFlags.AntiAlias);

        int[] sky = _dark
            ? new int[] { Color.ParseColor("#1B2233"), Color.ParseColor("#4B4A5E"), Color.ParseColor("#A9826C") }
            : new int[] { Color.ParseColor("#7F9FB5"), Color.ParseColor("#C2C9C4"), Color.ParseColor("#EFD9B8") };
        using (var shader = new LinearGradient(0, 0, 0, h, sky, new[] { 0f, 0.6f, 1f }, Shader.TileMode.Clamp!))
        {
            paint.SetShader(shader);
            canvas.DrawRect(0, 0, w, h, paint);
            paint.SetShader(null);
        }

        if (_dark)
        {
            paint.Color = Color.Argb(150, 255, 255, 255);
            for (int i = 0; i < 34; i++)
                canvas.DrawCircle(w * (i * 97 % 768) / 768f, h * (i * 53 % 170) / 404f, h * (0.7f + i % 3 * 0.4f) / 404f, paint);
        }

        paint.Color = Color.ParseColor(_dark ? "#E8D8B6" : "#FFF4D6");
        canvas.DrawCircle(w * 0.755f, h * 0.26f, h * 0.08f, paint);

        string[] hills = _dark ? new[] { "#4A5163", "#303B45", "#1C2629" } : new[] { "#8FA79A", "#6F8C7A", "#56705F" };
        Hill(canvas, paint, w, h, hills[0], 0.62f, 0.10f, 0.15f);
        Hill(canvas, paint, w, h, hills[1], 0.72f, 0.09f, 0.55f);
        Hill(canvas, paint, w, h, hills[2], 0.84f, 0.06f, 0.95f);
    }

    private static void Hill(Canvas canvas, Paint paint, float w, float h, string color, float level, float rise, float shift)
    {
        using var p = new Path();
        p.MoveTo(0, h);
        for (int i = 0; i <= 48; i++)
        {
            double t = i / 48.0;
            double wave = Math.Sin((t * 1.6 + shift) * Math.PI * 2) * 0.6 + Math.Sin((t * 0.7 + shift * 2) * Math.PI * 2) * 0.4;
            p.LineTo((float)(w * t), (float)(h * (level - rise * wave)));
        }
        p.LineTo(w, h);
        p.Close();
        paint.Color = Color.ParseColor(color);
        canvas.DrawPath(p, paint);
    }
}
