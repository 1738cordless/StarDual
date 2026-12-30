using System;
using Android.Content;
using Android.Graphics;
using Android.Graphics.Drawables;
using ValleyDuo.Services;

namespace ValleyDuo.UI;

/// <summary>
/// The background picture: the person's own artwork, or a small pixel farm until they pick one. Also comes as a blurred
/// copy, to put behind text. Darken that one with a layer of the theme's background colour on top.
/// </summary>
public static class HomeArt
{
    private const int BlurHeight = 90, SoftHeight = 270;

    private static Bitmap? _farm, _blurred, _blurredFrom, _soft, _softFrom;

    public static Drawable Picture(Context ctx)
    {
        var own = SteamGridDbService.LoadHeroBitmap();
        var picture = new BitmapDrawable(ctx.Resources, own ?? Farm(ctx));
        // Smoothing would turn the farm's pixels to mush.
        picture.SetFilterBitmap(own != null);
        return picture;
    }

    /// <summary>Very small, so it costs next to nothing to keep; stretching it back to full size smooths it further.</summary>
    public static Drawable Blurred(Context ctx)
    {
        var from = SteamGridDbService.LoadHeroBitmap() ?? Farm(ctx);
        if (_blurred == null || !ReferenceEquals(_blurredFrom, from))
        {
            _blurred = Blur(from, BlurHeight);
            _blurredFrom = from;
        }
        var picture = new BitmapDrawable(ctx.Resources, _blurred);
        picture.SetFilterBitmap(true);
        return picture;
    }

    /// <summary>Only slightly out of focus, for a screen that shows nothing but the picture.</summary>
    public static Drawable Soft(Context ctx)
    {
        var from = SteamGridDbService.LoadHeroBitmap() ?? Farm(ctx);
        if (_soft == null || !ReferenceEquals(_softFrom, from))
        {
            _soft = Blur(from, SoftHeight);
            _softFrom = from;
        }
        var picture = new BitmapDrawable(ctx.Resources, _soft);
        picture.SetFilterBitmap(true);
        return picture;
    }

    /// <summary>A blurred copy of any picture. Takes a moment, so call it in the background.</summary>
    public static Bitmap BlurredCopy(Bitmap picture) => Blur(picture, BlurHeight);

    private static Bitmap Farm(Context ctx)
        => _farm ??= BitmapFactory.DecodeResource(ctx.Resources, Resource.Drawable.home_farm, new BitmapFactory.Options { InScaled = false })!;

    private static Bitmap Blur(Bitmap source, int height)
    {
        // Halving step by step, because shrinking a large picture in one go skips most of its pixels.
        var small = source;
        while (small.Height > height * 2) small = Shrink(small, small.Height / 2, source);
        if (small.Height > height) small = Shrink(small, height, source);

        int w = small.Width, h = small.Height;
        var pixels = new int[w * h];
        small.GetPixels(pixels, 0, w, 0, 0, w, h);
        if (!ReferenceEquals(small, source)) small.Recycle();
        var other = new int[w * h];
        for (int pass = 0; pass < 3; pass++)
        {
            BlurLines(pixels, other, w, h, 1, w);
            BlurLines(other, pixels, h, w, w, 1);
        }
        return Bitmap.CreateBitmap(pixels, w, h, Bitmap.Config.Argb8888!)!;
    }

    private static Bitmap Shrink(Bitmap from, int height, Bitmap keep)
    {
        var small = Bitmap.CreateScaledBitmap(from, Math.Max(1, from.Width * height / from.Height), height, true)!;
        if (!ReferenceEquals(from, keep)) from.Recycle();
        return small;
    }

    /// <summary>Averages each pixel with its neighbours along one direction.</summary>
    private static void BlurLines(int[] from, int[] to, int length, int lines, int step, int lineStep)
    {
        const int reach = 2;
        for (int line = 0; line < lines; line++)
        {
            for (int i = 0; i < length; i++)
            {
                int r = 0, g = 0, b = 0;
                for (int k = -reach; k <= reach; k++)
                {
                    int c = from[line * lineStep + Math.Clamp(i + k, 0, length - 1) * step];
                    r += (c >> 16) & 255;
                    g += (c >> 8) & 255;
                    b += c & 255;
                }
                const int n = reach * 2 + 1;
                to[line * lineStep + i * step] = unchecked((int)0xFF000000) | (r / n << 16) | (g / n << 8) | (b / n);
            }
        }
    }
}
