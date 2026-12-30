using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Android.Content;
using Android.Graphics;
using Android.Widget;
using ValleyDuo.Services;
using Path = System.IO.Path;

namespace ValleyDuo.UI;

/// <summary>
/// Shows a picture from the web. Downloading and decoding never run on the UI thread, and a view that is
/// reused for another mod drops its old picture at once, so a card can't flash the previous mod's cover.
/// </summary>
public sealed class ModImageView : ImageView
{
    private const long MemoryBudget = 80_000_000;
    private const long DiskBudget = 160_000_000;

    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(30) };
    private static readonly SemaphoreSlim Slots = new(4);
    // Everything below is only touched on the UI thread.
    private static readonly Dictionary<string, LinkedListNode<(string Key, Bitmap Image)>> Memory = new();
    private static readonly LinkedList<(string Key, Bitmap Image)> Recent = new();
    private static readonly Dictionary<string, List<ModImageView>> Waiting = new();
    private static long _memoryUsed;
    private static bool _trimmedDisk;

    private volatile string _wanted = "";

    public ModImageView(Context ctx) : base(ctx) { }

    /// <summary>Called with the picture's width and height once it is on screen.</summary>
    public Action<int, int>? Loaded { get; set; }
    public Action? Failed { get; set; }
    public int FadeMs { get; set; } = 160;
    /// <summary>The picture on screen, or null while there is none.</summary>
    public Bitmap? Picture => (Drawable as Android.Graphics.Drawables.BitmapDrawable)?.Bitmap;

    /// <summary>A picture that was shown a moment ago at this width, if it is still kept.</summary>
    public static Bitmap? FromMemory(string? url, int widthPx)
        => url is { Length: > 0 } && Memory.TryGetValue($"{widthPx}|{url}", out var hit) ? hit.Value.Image : null;

    public void Load(string? url, int widthPx)
    {
        var key = string.IsNullOrWhiteSpace(url) ? "" : $"{widthPx}|{url}";
        if (key == _wanted && Drawable is Android.Graphics.Drawables.BitmapDrawable shown) { Loaded?.Invoke(shown.IntrinsicWidth, shown.IntrinsicHeight); return; }
        _wanted = key;
        Animate()?.Cancel();
        SetImageDrawable(null);
        if (key.Length == 0) return;

        if (Memory.TryGetValue(key, out var hit))
        {
            Recent.Remove(hit);
            Recent.AddFirst(hit);
            Show(hit.Value.Image, animate: false);
            return;
        }

        Alpha = 0f;
        if (Waiting.TryGetValue(key, out var waiting)) { lock (waiting) waiting.Add(this); return; }
        var views = Waiting[key] = new List<ModImageView> { this };
        _ = FetchAsync(key, url!, widthPx, views);
    }

    private static async Task FetchAsync(string key, string url, int widthPx, List<ModImageView> views)
    {
        var post = SynchronizationContext.Current;
        Bitmap? image = null;
        bool skipped = false;
        await Task.Run(async () =>
        {
            await Slots.WaitAsync();
            try
            {
                // Scrolled past before its turn came: leave the connection to the cards on screen.
                ModImageView[] now;
                lock (views) now = views.ToArray();
                if (now.All(v => v._wanted != key)) { skipped = true; return; }
                image = await ReadAsync(url, widthPx);
            }
            catch { }
            finally { Slots.Release(); }
        });

        void Finish()
        {
            Waiting.Remove(key);
            if (image != null) Remember(key, image);
            foreach (var view in views.Where(v => v._wanted == key))
            {
                if (image != null) view.Show(image, animate: true);
                else if (skipped) { view._wanted = ""; view.Load(url, widthPx); }
                else view.Failed?.Invoke();
            }
        }
        if (post == null) new Android.OS.Handler(Android.OS.Looper.MainLooper!).Post(Finish);
        else Finish();
    }

    private void Show(Bitmap image, bool animate)
    {
        SetImageBitmap(image);
        if (animate && UiMotion.Enabled) Animate()?.Alpha(1f).SetStartDelay(0).SetDuration(FadeMs).Start();
        else Alpha = 1f;
        Loaded?.Invoke(image.Width, image.Height);
    }

    private static void Remember(string key, Bitmap image)
    {
        if (Memory.ContainsKey(key)) return;
        Memory[key] = Recent.AddFirst((key, image));
        _memoryUsed += image.ByteCount;
        while (_memoryUsed > MemoryBudget && Recent.Count > 1)
        {
            var (oldKey, old) = Recent.Last!.Value;
            Recent.RemoveLast();
            Memory.Remove(oldKey);
            _memoryUsed -= old.ByteCount;
            // Lets go of our handle only. A view that still shows the picture keeps it alive.
            old.Dispose();
        }
    }

    private static async Task<Bitmap?> ReadAsync(string url, int widthPx)
    {
        var folder = Path.Combine(AppPaths.Artwork, "mod-images");
        var file = Path.Combine(folder, Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(url))));
        byte[] bytes;
        if (File.Exists(file))
        {
            bytes = await File.ReadAllBytesAsync(file);
            try { File.SetLastAccessTimeUtc(file, DateTime.UtcNow); } catch { }
        }
        else
        {
            bytes = await Http.GetByteArrayAsync(url);
            try
            {
                Directory.CreateDirectory(folder);
                TrimDisk(folder);
                var part = $"{file}.{Guid.NewGuid():N}.part";
                await File.WriteAllBytesAsync(part, bytes);
                File.Move(part, file, overwrite: true);
            }
            catch { }
        }

        var size = new BitmapFactory.Options { InJustDecodeBounds = true };
        BitmapFactory.DecodeByteArray(bytes, 0, bytes.Length, size);
        if (size.OutWidth <= 0) { try { File.Delete(file); } catch { } return null; }
        int sample = 1;
        while (size.OutWidth / (sample * 2) >= widthPx || (long)size.OutWidth * size.OutHeight / (sample * sample) > 6_000_000) sample *= 2;
        var image = BitmapFactory.DecodeByteArray(bytes, 0, bytes.Length, new BitmapFactory.Options { InSampleSize = sample });
        image?.PrepareToDraw();
        return image;
    }

    private static void TrimDisk(string folder)
    {
        if (_trimmedDisk) return;
        _trimmedDisk = true;
        var files = new DirectoryInfo(folder).GetFiles().OrderByDescending(f => f.LastAccessTimeUtc).ToList();
        long total = 0;
        foreach (var f in files)
            if ((total += f.Length) > DiskBudget)
                try { f.Delete(); } catch { }
    }
}
