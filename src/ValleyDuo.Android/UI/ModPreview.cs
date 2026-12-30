using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Android.Animation;
using Android.Content;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.Text;
using Android.Views;
using Android.Views.Animations;
using Android.Widget;
using AndroidX.RecyclerView.Widget;
using ValleyDuo.Services;
using ValleyDuo.Services.Mods;
using Orientation = Android.Widget.Orientation;

namespace ValleyDuo.UI;

/// <summary>
/// One mod, on the whole screen, built like the home screen. The first page is the mod's pictures with its name and
/// buttons at the bottom left. Going down blurs the picture behind what the mod needs and its full description.
/// Opening grows the card's cover into the banner, and closing puts it back into the card.
/// </summary>
public sealed class ModPreview : FrameLayout
{
    private const int MatchParent = ViewGroup.LayoutParams.MatchParent;
    private const int WrapContent = ViewGroup.LayoutParams.WrapContent;
    private const int NextPictureMs = 7000;

    private readonly ModsView _page;
    private readonly MainActivity _activity;
    private readonly ValleyTheme _theme;
    private readonly Stack<(ModEntry Entry, NexusModDetails? Details, string? Need)> _history = new();
    private readonly CancellationTokenSource _closed = new();
    private readonly HashSet<int> _askedFor = new();
    private readonly Color _soft = Color.Argb(215, 255, 255, 255);

    private ModEntry _entry;
    private NexusModDetails? _details;
    private bool _detailsFailed, _closing, _opened;
    private ValueAnimator? _animator;
    private int _shown;

    // Behind the page
    private View _shade = null!;
    private Banner _banner = null!;
    private ImageView _lastPicture = null!, _blurredPicture = null!;
    private ModImageView _picture = null!;
    private FrameLayout _blurred = null!;
    // The first page
    private ScrollView _scroll = null!;
    private FrameLayout _first = null!;
    private View _back = null!;
    private TextView _title = null!, _byline = null!, _summary = null!, _status = null!;
    private LinearLayout _buttons = null!;
    private RecyclerView _strip = null!;
    private StripAdapter _stripAdapter = null!;
    // The second page
    private LinearLayout _second = null!, _needs = null!, _facts = null!, _description = null!;
    private int _textWidth;
    // One whole picture
    private FrameLayout? _whole;
    private ModImageView? _wholePicture;
    private TextView? _wholeCount;

    private List<string> _pictures = new();
    private int _at;
    private int _turnId;
    private bool _pickedPicture;

    public ModPreview(ModsView page, ValleyTheme theme, ModEntry entry, ModCard? card) : base(page.Activity)
    {
        _page = page;
        _activity = page.Activity;
        _theme = theme;
        _entry = entry;
        Clickable = true; // Taps must not reach the list behind it.
        Focusable = false;
        UiKit.DisableSystemFocusWash(this);
        Build(page.Width, page.Height);
        Fill();
        Open(card);
    }

    private int Dp(float v) => UiKit.Dp(_activity, v);

    protected override void OnSizeChanged(int w, int h, int oldw, int oldh)
    {
        base.OnSizeChanged(w, h, oldw, oldh);
        if (oldw == 0 || _closing) return;
        Post(() =>
        {
            if (Handle == IntPtr.Zero || _closing) return;
            _animator?.Cancel();
            Build(w, h);
            _pictures = new(); // The new views have nothing in them yet.
            Fill();
            _opened = true;
            FocusStop(_buttons.GetChildAt(0));
        });
    }

    // ==================== Frame ====================

    private void Build(int width, int height)
    {
        RemoveAllViews();
        _whole = null;
        bool wide = width > height;
        int side = Dp(wide ? 32 : 20);

        _shade = new View(_activity);
        _shade.SetBackgroundColor(_theme.Parse(_theme.Background));
        AddView(_shade, new LayoutParams(MatchParent, MatchParent));

        // The picture before this one stays below until the new one has faded in, so the screen is never empty.
        _banner = new Banner(_activity);
        _banner.SetBackgroundColor(Color.Rgb(14, 15, 20));
        _lastPicture = new ImageView(_activity);
        _lastPicture.SetScaleType(ImageView.ScaleType.CenterCrop);
        _banner.AddView(_lastPicture, new LayoutParams(MatchParent, MatchParent));
        _picture = new ModImageView(_activity) { FadeMs = 480 };
        _picture.SetScaleType(ImageView.ScaleType.CenterCrop);
        _picture.Loaded = (_, _) => PictureArrived();
        _picture.Failed = () => TurnLater();
        _banner.AddView(_picture, new LayoutParams(MatchParent, MatchParent));
        AddView(_banner, new LayoutParams(MatchParent, MatchParent));

        _blurred = new FrameLayout(_activity) { Focusable = false };
        _blurredPicture = new ImageView(_activity);
        _blurredPicture.SetScaleType(ImageView.ScaleType.CenterCrop);
        _blurredPicture.SetBackgroundColor(Color.Rgb(14, 15, 20));
        _blurred.AddView(_blurredPicture, new LayoutParams(MatchParent, MatchParent));
        var dim = new View(_activity);
        dim.SetBackgroundColor(UiKit.WithAlpha(_theme.Parse(_theme.Background), _theme.IsDark ? 0.74f : 0.84f));
        _blurred.AddView(dim, new LayoutParams(MatchParent, MatchParent));
        AddView(_blurred, new LayoutParams(MatchParent, MatchParent));

        _scroll = UiKit.ScrollContainer(_activity, _theme, out var content, fullBleedTop: true);
        _scroll.SetBackgroundColor(Color.Transparent);
        AddView(_scroll, new LayoutParams(MatchParent, MatchParent));
        BuildFirst(wide, width, height, side);
        content.AddView(_first, new LinearLayout.LayoutParams(MatchParent, height));
        BuildSecond(wide, width, height, side);
        content.AddView(_second, new LinearLayout.LayoutParams(MatchParent, WrapContent));
        content.SetPadding(0, 0, 0, 0);
        ((GlideScrollView)_scroll).SetPages(_first, _second);

        // The banner arrives from the card, so it doesn't need the home screen's own entrance as well.
        bool quiet = UiKit.SuppressEntranceAnimations;
        UiKit.SuppressEntranceAnimations = true;
        UiMotion.AttachBackdrop(_scroll, _banner.Zoom, _blurred, _first, height, _second);
        UiKit.SuppressEntranceAnimations = quiet;
        _scroll.ScrollChange += (_, e) => { if (e.ScrollY == 0 && e.OldScrollY > 0) TurnLater(); };
    }

    private void BuildFirst(bool wide, int width, int height, int side)
    {
        _first = new FrameLayout(_activity) { Focusable = false };
        UiKit.DisableSystemFocusWash(_first);
        _first.SetClipChildren(false);

        // The pictures can have any colour, so the text always sits on a dark corner.
        var below = new View(_activity) { Background = Fade(GradientDrawable.Orientation.TopBottom!, 0, 225) };
        _first.AddView(below, new LayoutParams(MatchParent, height * 3 / 4, GravityFlags.Bottom));
        if (wide)
        {
            var beside = new View(_activity) { Background = Fade(GradientDrawable.Orientation.RightLeft!, 0, 205) };
            _first.AddView(beside, new LayoutParams(width * 7 / 10, MatchParent, GravityFlags.Start));
        }

        _back = UiKit.IconChipButton(_activity, _theme, UiIconKind.Back, null, Back, overlayGlass: true, focusKey: "mod:back");
        _back.ContentDescription = "Back to the list";
        _first.AddView(_back, new LayoutParams(Dp(40), Dp(40), GravityFlags.Top | GravityFlags.Start) { LeftMargin = side, TopMargin = Dp(22) });

        var words = new LinearLayout(_activity) { Orientation = Orientation.Vertical, Focusable = false };
        words.SetClipChildren(false);
        words.SetClipToPadding(false);
        TextView Words(float sp, Color ink, int lines, int gap)
        {
            var tv = new TextView(_activity) { TextSize = sp, Ellipsize = TextUtils.TruncateAt.End };
            tv.SetMaxLines(lines);
            tv.SetTextColor(ink);
            words.AddView(tv, new LinearLayout.LayoutParams(wide ? (int)(width * 0.56f) : MatchParent, WrapContent) { BottomMargin = Dp(gap) });
            return tv;
        }
        _byline = Words(12.5f, _soft, 1, 3);
        _title = Words(wide ? 34f : 27f, Color.White, 2, 6);
        _title.SetTypeface(UiKit.Medium, TypefaceStyle.Normal);
        _title.SetLineSpacing(0f, 0.95f);
        _summary = Words(14f, _soft, wide ? 2 : 3, 10);
        _summary.SetLineSpacing(0f, 1.15f);
        _status = Words(13.5f, Color.White, 1, 14);
        _status.SetTypeface(UiKit.Medium, TypefaceStyle.Normal);
        _status.CompoundDrawablePadding = Dp(8);

        _buttons = new LinearLayout(_activity) { Orientation = Orientation.Horizontal, Focusable = false };
        _buttons.SetClipChildren(false);
        if (wide) words.AddView(_buttons);
        else
        {
            var row = new HorizontalScrollView(_activity) { HorizontalScrollBarEnabled = false, Focusable = false };
            row.SetClipChildren(false);
            row.AddView(_buttons);
            words.AddView(row);
        }

        _strip = new RecyclerView(_activity) { HorizontalScrollBarEnabled = false, Focusable = false, HasFixedSize = true };
        UiKit.DisableSystemFocusWash(_strip);
        _strip.SetClipToPadding(false);
        _strip.SetItemAnimator(null);
        _strip.SetLayoutManager(new StripLayout(_activity));
        _stripAdapter = new StripAdapter(this);
        _strip.SetAdapter(_stripAdapter);

        if (wide)
        {
            _first.AddView(words, new LayoutParams(WrapContent, WrapContent, GravityFlags.Bottom | GravityFlags.Start) { LeftMargin = side, BottomMargin = Dp(30) });
            _first.AddView(_strip, new LayoutParams(0, Dp(64), GravityFlags.Bottom | GravityFlags.End) { RightMargin = side - Dp(4), BottomMargin = Dp(23) });
        }
        else
        {
            words.AddView(_strip, new LinearLayout.LayoutParams(MatchParent, Dp(64)) { TopMargin = Dp(14) });
            _first.AddView(words, new LayoutParams(MatchParent, WrapContent, GravityFlags.Bottom) { LeftMargin = side, RightMargin = side, BottomMargin = Dp(24) });
        }
    }

    private static GradientDrawable Fade(GradientDrawable.Orientation way, int from, int to)
        => new(way, new int[] { Color.Argb(from, 6, 7, 10), Color.Argb((from + to) * 3 / 5, 6, 7, 10), Color.Argb(to, 6, 7, 10) });

    private void BuildSecond(bool wide, int width, int height, int side)
    {
        _second = new LinearLayout(_activity) { Orientation = Orientation.Vertical, Focusable = false };
        UiKit.DisableSystemFocusWash(_second);
        _second.SetClipChildren(false);
        _second.SetClipToPadding(false);
        _second.SetPadding(side - Dp(16), Dp(26), side, Dp(48));
        _second.SetMinimumHeight(height);

        LinearLayout Column()
        {
            var column = new LinearLayout(_activity) { Orientation = Orientation.Vertical, Focusable = false };
            column.SetClipChildren(false);
            return column;
        }
        _needs = Column();
        _facts = Column();
        _description = Column();
        // Takes the focus while someone reads, so that up and down scroll through the text.
        _description.Focusable = true;
        _description.DescendantFocusability = DescendantFocusability.BlockDescendants;
        UiKit.DisableSystemFocusWash(_description);
        UiKit.SetFocusKey(_description, "mod:text");
        _description.SetPadding(Dp(16), Dp(18), 0, 0);

        int factsWidth = Dp(168), gap = Dp(40);
        int column = width - side - (side - Dp(16)) - (wide ? factsWidth + gap : 0);
        _textWidth = column - Dp(16);
        if (wide)
        {
            var both = new LinearLayout(_activity) { Orientation = Orientation.Horizontal, Focusable = false, BaselineAligned = false };
            both.SetClipChildren(false);
            var main = Column();
            main.AddView(_needs);
            main.AddView(_description, new LinearLayout.LayoutParams(MatchParent, WrapContent));
            both.AddView(main, new LinearLayout.LayoutParams(column, WrapContent));
            both.AddView(_facts, new LinearLayout.LayoutParams(factsWidth, WrapContent) { LeftMargin = gap });
            _second.AddView(both);
        }
        else
        {
            _facts.SetPadding(Dp(16), Dp(16), 0, 0);
            _second.AddView(_needs);
            _second.AddView(_facts);
            _second.AddView(_description, new LinearLayout.LayoutParams(MatchParent, WrapContent));
        }
    }

    // ==================== Opening and closing ====================

    private void Open(ModCard? card)
    {
        _shade.Alpha = _scroll.Alpha = 0f;
        _banner.Visibility = ViewStates.Invisible;
        // Everything has a size by the time this runs.
        Post(() =>
        {
            if (Handle == IntPtr.Zero || _closing) return;
            _banner.StartFrom(card);
            if (card != null) card.CoverHidden = true;
            _banner.Visibility = ViewStates.Visible;
            FocusStop(_buttons.GetChildAt(0));
            Animate(0f, 1f, 420, () =>
            {
                _opened = true;
                if (card != null) card.CoverHidden = false;
                _page.SetCovered(true);
                _ = LoadDetailsAsync();
                TurnLater();
            });
        });
    }

    public void Back()
    {
        if (_closing) return;
        if (_whole != null) { CloseWhole(); return; }
        if (_history.Count == 0) { Close(); return; }
        var (entry, details, need) = _history.Pop();
        ShowEntry(entry, details, need);
    }

    public void Close()
    {
        if (_closing) return;
        _closing = true;
        _closed.Cancel();
        CloseWhole();
        _page.SetCovered(false);
        var card = _page.FindCard(_entry.Key);
        _banner.StartFrom(card);
        if (card != null) card.CoverHidden = true;
        float from = _animator?.IsRunning == true ? _banner.Progress : 1f;
        Animate(from, 0f, 300, () =>
        {
            if (card != null) card.CoverHidden = false;
            _page.PreviewClosed(this);
        });
    }

    private void Animate(float from, float to, int ms, Action done)
    {
        // Let go of it first: cancelling ends it, and only an animation that is still current may finish its work.
        var running = _animator;
        _animator = null;
        running?.Cancel();
        float blurredFrom = _blurred.Alpha;
        void Show(float p)
        {
            _shade.Alpha = p;
            _banner.Progress = p;
            // The words are only there while the picture is nearly full size.
            float words = Math.Clamp(p * 2.5f - 1.5f, 0f, 1f);
            _scroll.Alpha = words;
            if (_closing) _blurred.Alpha = blurredFrom * words;
        }
        if (!UiMotion.Enabled)
        {
            Show(to);
            done();
            return;
        }
        Show(from);
        var run = _animator = ValueAnimator.OfFloat(from, to)!;
        run.SetDuration(ms);
        run.SetInterpolator(new PathInterpolator(0.2f, 0f, 0f, 1f));
        run.Update += (_, e) => Show((float)e.Animation!.AnimatedValue!);
        run.AnimationEnd += (_, _) => { if (_animator == run) done(); };
        run.Start();
    }

    protected override void OnDetachedFromWindow()
    {
        base.OnDetachedFromWindow();
        _turnId++;
        _closed.Cancel();
        var running = _animator;
        _animator = null;
        running?.Cancel();
    }

    /// <summary>Follows a needed mod to its own page. Back returns to this one.</summary>
    public void Show(ModEntry entry)
    {
        if (_closing) return;
        var need = FindFocus() is { } focused && ReferenceEquals(focused.Parent, _needs) ? UiKit.GetFocusKey(focused) : null;
        _history.Push((_entry, _details, need));
        ShowEntry(entry, null, null);
    }

    /// <summary>Fills the page with a mod. Coming back, the cursor returns to the needed mod it left from.</summary>
    private void ShowEntry(ModEntry entry, NexusModDetails? details, string? need)
    {
        _entry = new ModEntry { Installed = _page.FindInstalled(entry), Nexus = entry.Nexus };
        _details = details;
        _detailsFailed = false;
        _pickedPicture = false;
        _pictures = new();
        UiMotion.JumpTo(_scroll, need == null ? 0 : _first.Height);
        Fill();
        var row = need == null ? null : UiKit.FindViewByFocusKey(_needs, need);
        if (row != null) FocusStop(row); else GoToFirst();
        UiMotion.FadeIn(_scroll, 260);
        if (details == null) _ = LoadDetailsAsync();
    }

    public void InstalledModsChanged()
    {
        if (_closing) return;
        if (_entry.Installed != null && _page.FindInstalled(_entry) == null && _entry.Nexus == null) { Close(); return; }
        _entry = new ModEntry { Installed = _page.FindInstalled(_entry), Nexus = _entry.Nexus };
        FillWords();
        FillButtons();
        FillNeeds();
        FillFacts();
    }

    public void DownloadChanged()
    {
        if (_closing || _entry.NexusModId is not { } id || UiKit.FindViewByFocusKey(_buttons, "mod:download") is not Button button) return;
        // Changing the label is enough while it runs. Building the buttons again on every percent would drop the focus.
        if (ModDownloads.ProgressOf(id) is not { } text) { FillButtons(); return; }
        button.Text = text;
        FitStrip();
    }

    // ==================== Pictures ====================

    private void FillPictures()
    {
        var pictures = _details?.Images.Count > 0 ? _details.Images.ToList()
            : _entry.Nexus?.PictureUrl is { Length: > 0 } cover ? new List<string> { cover } : new List<string>();
        bool newMod = _pictures.Count == 0;
        if (!newMod && pictures.SequenceEqual(_pictures)) return;
        var current = newMod ? null : _pictures[Math.Min(_at, _pictures.Count - 1)];
        _pictures = pictures;
        _at = Math.Max(0, current == null ? 0 : pictures.IndexOf(current));
        _stripAdapter.NotifyDataSetChanged();
        _strip.Visibility = pictures.Count > 1 ? ViewStates.Visible : ViewStates.Invisible;
        if (!newMod && current != null && pictures.Contains(current)) return;

        // The card's own cover is already here, so it stands in until the large picture arrives.
        _picture.Load(null, 0);
        _lastPicture.SetImageDrawable(null);
        _blurredPicture.SetImageDrawable(null);
        if (ModImageView.FromMemory(ModCard.CoverUrl(_entry.Nexus), _page.CoverWidth) is { } small)
        {
            _lastPicture.SetImageBitmap(small);
            _ = BlurAsync(small);
        }
        else if (pictures.Count == 0) _lastPicture.SetImageDrawable(HomeArt.Blurred(_activity));
        if (pictures.Count == 0) _blurredPicture.SetImageDrawable(HomeArt.Blurred(_activity));
        else _picture.Load(pictures[_at], Math.Max(_page.Width, _page.Height));
    }

    private void PictureArrived()
    {
        if (_picture.Picture is { } bitmap) _ = BlurAsync(bitmap);
        TurnLater();
    }

    private async Task BlurAsync(Bitmap picture)
    {
        int at = _at;
        var entry = _entry.Key;
        try
        {
            var soft = await Task.Run(() => HomeArt.BlurredCopy(picture));
            if (Handle == IntPtr.Zero || _closing || at != _at || entry != _entry.Key) return;
            var drawable = new BitmapDrawable(_activity.Resources, soft);
            drawable.SetFilterBitmap(true);
            _blurredPicture.SetImageDrawable(drawable);
        }
        catch (Exception ex) { Android.Util.Log.Info("ValleyDuo.Mods", $"No blurred picture: {ex.Message}"); }
    }

    /// <summary>L1 and R1, and the strip of small pictures.</summary>
    public void TurnPicture(int by) => ShowPicture(_at + by, picked: true);

    private void ShowPicture(int index, bool picked)
    {
        if (picked) _pickedPicture = true;
        if (_closing || index < 0 || index >= _pictures.Count || index == _at) return;
        int before = _at;
        _at = index;
        // The bitmap, not the drawable: the view uses one drawable for all its pictures, and would empty it.
        if (_picture.Picture is { } old && _picture.Alpha > 0.5f) _lastPicture.SetImageBitmap(old);
        _picture.Load(_pictures[index], Math.Max(_page.Width, _page.Height));
        _stripAdapter.Mark(before);
        _stripAdapter.Mark(index);
        if (UiMotion.Enabled) _strip.SmoothScrollToPosition(index); else _strip.ScrollToPosition(index);
        ShowWholePicture();
        // Its small picture can scroll out of sight, and would take the cursor with it.
        if (FindFocus() is { } focused && ReferenceEquals(focused.Parent, _strip)) FocusStrip(index);
    }

    /// <summary>The banner goes through the pictures by itself, once, until the person picks one.</summary>
    private void TurnLater()
    {
        int id = ++_turnId;
        PostDelayed(() =>
        {
            if (id != _turnId || Handle == IntPtr.Zero || _closing || _pickedPicture || !UiMotion.Enabled || _whole != null) return;
            if (!_opened || _scroll.ScrollY > 0 || !HasWindowFocus || _at >= _pictures.Count - 1) return;
            ShowPicture(_at + 1, picked: false);
        }, NextPictureMs);
    }

    // ---- One whole picture, because the banner cuts off its edges

    private void OpenWhole()
    {
        if (_whole != null || _pictures.Count == 0) return;
        _pickedPicture = true;
        _whole = new FrameLayout(_activity) { Focusable = true, Clickable = true, ContentDescription = "Picture. Press B to go back" };
        UiKit.DisableSystemFocusWash(_whole);
        _whole.SetBackgroundColor(Color.Argb(245, 6, 7, 10));
        _whole.Click += (_, _) => CloseWhole();
        _wholePicture = new ModImageView(_activity);
        _wholePicture.SetScaleType(ImageView.ScaleType.FitCenter);
        _whole.AddView(_wholePicture, new LayoutParams(MatchParent, MatchParent));
        _wholeCount = UiKit.Pill(_activity, "", Color.Argb(170, 6, 7, 10), Color.White);
        _whole.AddView(_wholeCount, new LayoutParams(WrapContent, WrapContent, GravityFlags.Bottom | GravityFlags.CenterHorizontal) { BottomMargin = Dp(14) });
        AddView(_whole, new LayoutParams(MatchParent, MatchParent));
        ShowWholePicture();
        UiKit.FocusAndScrollIntoView(_whole, null);
        UiMotion.FadeIn(_whole, 160);
    }

    private void ShowWholePicture()
    {
        if (_whole == null) return;
        _wholePicture!.Load(_pictures[_at], Math.Max(_page.Width, _page.Height));
        _wholeCount!.Text = $"{_at + 1} / {_pictures.Count}";
        _wholeCount.Visibility = _pictures.Count > 1 ? ViewStates.Visible : ViewStates.Gone;
    }

    private void CloseWhole()
    {
        if (_whole is not { } whole) return;
        _whole = null;
        if (!_closing) FocusStrip(_at);
        RemoveView(whole);
    }

    // ==================== First page ====================

    private void Fill()
    {
        FillPictures();
        FillWords();
        FillButtons();
        FillNeeds();
        FillFacts();
        FillDescription();
    }

    private void FillWords()
    {
        var nexus = _entry.Nexus;
        _title.Text = _entry.Name;
        _byline.Text = string.Join("     ", new[] { nexus?.Category ?? "", _entry.Author.Length > 0 ? $"by {_entry.Author}" : "" }.Where(s => s.Length > 0));
        _byline.Visibility = _byline.Text!.Length > 0 ? ViewStates.Visible : ViewStates.Gone;
        _summary.Text = ShortText;
        _summary.Visibility = ShortText.Length > 0 ? ViewStates.Visible : ViewStates.Gone;

        // The one thing to know before pressing a button.
        var needs = Needs();
        var problem = Problems(needs).FirstOrDefault();
        bool blocked = needs.Any(n => n.Blocks);
        var (icon, colour, text) = problem != null ? (UiIconKind.Warning, Color.Rgb(255, 138, 122), problem.Title)
            : blocked ? (UiIconKind.Link, Color.Rgb(255, 205, 120), ModNeeds.Headline(needs))
            : _entry.Installed is { IsEnabled: false } ? (UiIconKind.Power, _soft, "Installed, but turned off")
            : _entry.Installed != null ? (UiIconKind.Check, Color.Rgb(150, 220, 160), "Installed and ready to play")
            : (UiIconKind.Check, Color.Rgb(150, 220, 160), ModNeeds.Headline(needs));
        _status.Text = text;
        _status.SetTextColor(colour);
        _status.SetCompoundDrawables(UiIcons.Create(_activity, icon, colour, 17), null, null, null);
    }

    private string ShortText => (_entry.Nexus?.Summary is { Length: > 0 } s ? s : _entry.Installed?.Description ?? "").Trim();

    private void FillButtons()
    {
        int focused = Enumerable.Range(0, _buttons.ChildCount).FirstOrDefault(i => _buttons.GetChildAt(i)!.IsFocused, -1);
        _buttons.RemoveAllViews();
        var mod = _entry.Installed;

        void Add(string key, string text, UiIconKind icon, Action onClick)
        {
            bool main = _buttons.ChildCount == 0;
            var button = main
                ? UiKit.PrimaryButton(_activity, _theme, text, onClick, icon, "mod:" + key, onArt: true)
                : UiKit.ArtButton(_activity, _theme, text, onClick, icon, "mod:" + key);
            button.SetSingleLine(true);
            _buttons.AddView(button, new LinearLayout.LayoutParams(WrapContent, Dp(46)) { LeftMargin = main ? 0 : Dp(10) });
        }

        bool update = mod != null && !string.IsNullOrEmpty(mod.AvailableUpdateVersion);
        if (_entry.NexusModId is { } id && (mod == null || update))
        {
            Add("download", ModDownloads.ProgressOf(id) ?? (update ? $"Update to {mod!.AvailableUpdateVersion}" : "Download"), UiIconKind.Download,
                () => { if (ModDownloads.ProgressOf(id) == null) ModDownloads.Choose(_page, id, _entry.Name); });
        }
        if (mod != null) Add("toggle", mod.IsEnabled ? "Turn off" : "Turn on", UiIconKind.Power, () => _page.Toggle(mod));
        if (_entry.NexusModId is { } page)
            Add("nexus", "View on Nexus", UiIconKind.Link, () => _activity.OpenExternalUrl($"https://www.nexusmods.com/stardewvalley/mods/{page}"));
        if (mod != null && !mod.UniqueId.Equals("Cordless.ValleyDuo", StringComparison.OrdinalIgnoreCase))
            Add("remove", "Remove", UiIconKind.Trash, () => ConfirmRemove(mod));

        FitStrip();
        if (focused >= 0) FocusStop(_buttons.GetChildAt(Math.Min(focused, _buttons.ChildCount - 1)));
    }

    /// <summary>On a wide screen the strip gets the room beside the buttons: three and a half pictures at most, so that it
    /// shows there are more.</summary>
    private void FitStrip()
    {
        if (_page.Width <= _page.Height || _strip.LayoutParameters is not { } size) return;
        int one = Dp(92), any = MeasureSpec.MakeMeasureSpec(0, MeasureSpecMode.Unspecified);
        _buttons.Measure(any, any);
        int room = Math.Min(_page.Width - Dp(64) - _buttons.MeasuredWidth - Dp(20), Math.Min(_pictures.Count * one, one * 7 / 2));
        size.Width = Math.Max(0, room);
        _strip.LayoutParameters = size;
        _strip.Visibility = _pictures.Count > 1 && room >= one ? ViewStates.Visible : ViewStates.Invisible;
    }

    private void ConfirmRemove(InstalledModInfo mod)
        => UiKit.ShowConfirmModal(_activity, $"Remove {mod.Name}?", "The mod and its settings will be deleted from this device.", "Remove", () =>
        {
            try { ModManagerService.DeleteMod(mod); }
            catch (Exception ex) { _activity.ShowToast($"Couldn't remove {mod.Name}: {ex.Message}"); }
            _page.Reload();
        }, danger: true);

    // ==================== What it needs ====================

    private List<ModNeed> Needs()
    {
        var onNexus = _details?.Requirements ?? _entry.Nexus?.Requirements ?? new();
        return _entry.Installed is { } mod
            ? ModNeeds.FromInstalled(mod, onNexus, _page.Installed)
            : ModNeeds.FromNexus(onNexus, _page.Installed);
    }

    private List<ModProblem> Problems(List<ModNeed> needs)
    {
        if (_entry.Installed is { } mod) return mod.Problems.ToList();
        var problems = new List<ModProblem>();
        if (_entry.Nexus is { } nexus && NexusCatalog.FindKnownProblem(nexus, ModManagerService.KnownStatuses) is { } known) problems.Add(known);
        foreach (var need in needs.Where(n => !n.Optional && n.Installed?.Problems.Count > 0))
            problems.Add(new ModProblem($"Needs {need.Name}, which won't load", $"Your copy of {need.Name} has a problem of its own. {need.Installed!.Problems[0].Detail}"));
        return problems;
    }

    private void FillNeeds()
    {
        var focusedKey = FindFocus() is { } f && ReferenceEquals(f.Parent, _needs) ? UiKit.GetFocusKey(f) : null;
        _needs.RemoveAllViews();
        var needs = Needs();
        var problems = Problems(needs);
        foreach (var problem in problems) _needs.AddView(ProblemBox(problem));

        var required = needs.Where(n => !n.Optional).ToList();
        var optional = needs.Where(n => n.Optional).ToList();
        AddHeading("What it needs", required.Count == 0 ? "No other mods. You can use it right away."
            : required.All(n => !n.Blocks) ? "You have everything it needs."
            : required.Count(n => n.Blocks) == 1 ? "This mod won't work until you sort out the one marked below."
            : "This mod won't work until you sort out the ones marked below.");
        foreach (var need in required) _needs.AddView(NeedRow(need));
        if (optional.Count > 0)
        {
            AddHeading("Nice to have", "It works without these. The author suggests them as extras.");
            foreach (var need in optional) _needs.AddView(NeedRow(need));
        }
        if (_entry.Nexus?.UpdatedAt is { } updated && updated < NexusCatalog.Game16Release && problems.Count == 0)
            AddHeading("Older mod", $"Last updated {updated:MMMM yyyy}, before Stardew Valley 1.6, so it may not work with your game.");

        if (focusedKey != null) FocusStop(UiKit.FindViewByFocusKey(_needs, focusedKey) ?? Children(_needs).FirstOrDefault(v => v.Focusable) ?? _description);
        _ = FindCoversAsync(needs.Select(n => n.NexusModId).OfType<int>().ToList());
    }

    private void AddHeading(string title, string line)
    {
        var heading = UiKit.TitleText(_activity, _theme, title, 20f);
        heading.SetPadding(Dp(16), _needs.ChildCount > 0 ? Dp(16) : 0, 0, 0);
        _needs.AddView(heading);
        var under = UiKit.BodyText(_activity, _theme, line, 13.5f);
        under.SetPadding(Dp(16), Dp(3), 0, Dp(8));
        _needs.AddView(under);
    }

    /// <summary>Loads the covers of needed mods that aren't in the list yet, and then fills the rows once more.</summary>
    private async Task FindCoversAsync(List<int> ids)
    {
        ids = ids.Where(id => _page.InfoFor(id) == null && _askedFor.Add(id)).ToList();
        if (ids.Count == 0) return;
        await _page.FetchInfoAsync(ids);
        if (Handle != IntPtr.Zero && !_closing && ids.Any(id => _page.InfoFor(id) != null)) FillNeeds();
    }

    private View NeedRow(ModNeed need)
    {
        var row = new LinearLayout(_activity) { Orientation = Orientation.Horizontal, Focusable = true, Clickable = true, DescendantFocusability = DescendantFocusability.BlockDescendants };
        UiKit.DisableSystemFocusWash(row);
        row.SetGravity(GravityFlags.CenterVertical);
        row.SetPadding(Dp(16), Dp(8), Dp(16), Dp(8));
        row.Background = UiKit.RowBox(_activity, _theme);
        UiKit.SetFocusKey(row, "need:" + need.Name);

        var cover = new FrameLayout(_activity) { Background = UiKit.RoundedBox(UiKit.Glass(_theme, 0.10f), Dp(8)), ClipToOutline = true };
        var icon = UiKit.Icon(_activity, UiIconKind.Mods, UiKit.Glass(_theme, 0.45f), 20);
        cover.AddView(icon, new LayoutParams(Dp(20), Dp(20), GravityFlags.Center));
        var picture = new ModImageView(_activity);
        picture.SetScaleType(ImageView.ScaleType.CenterCrop);
        picture.Loaded = (_, _) => icon.Visibility = ViewStates.Invisible;
        cover.AddView(picture, new LayoutParams(MatchParent, MatchParent));
        row.AddView(cover, new LinearLayout.LayoutParams(Dp(76), Dp(43)) { RightMargin = Dp(14) });
        if (need.NexusModId is { } id && _page.InfoFor(id) is { } info) picture.Load(ModCard.CoverUrl(info), Dp(76));

        var words = new LinearLayout(_activity) { Orientation = Orientation.Vertical };
        words.AddView(OneLine(UiKit.TitleText(_activity, _theme, need.Name, 15f)));
        var state = UiKit.BodyText(_activity, _theme, need.Explanation, 12.5f);
        if (need.Blocks) state.SetTextColor(_theme.Parse(_theme.Warning));
        words.AddView(state);
        if (need.Note.Length > 0)
        {
            var note = UiKit.BodyText(_activity, _theme, $"The author says: {need.Note}", 12.5f, muted: true);
            note.SetMaxLines(2);
            note.Ellipsize = TextUtils.TruncateAt.End;
            words.AddView(note);
        }
        row.AddView(words, new LinearLayout.LayoutParams(0, WrapContent, 1f));

        if (need.State == NeedState.Ready)
            row.AddView(UiKit.Icon(_activity, UiIconKind.Check, _theme.Parse(_theme.Success), 20), new LinearLayout.LayoutParams(Dp(20), Dp(20)) { LeftMargin = Dp(14), RightMargin = Dp(6) });
        else
        {
            var action = UiKit.TitleText(_activity, _theme, need.Action, 13f);
            action.SetPadding(Dp(16), Dp(7), Dp(16), Dp(7));
            action.Background = UiKit.RoundedBox(UiKit.ButtonFill(_theme), 999f);
            row.AddView(action, new LinearLayout.LayoutParams(WrapContent, WrapContent) { LeftMargin = Dp(14) });
        }

        row.ContentDescription = string.Join(". ", new[] { need.Name, need.Explanation, need.Action }.Where(s => s.Length > 0));
        row.Click += (_, _) => Pick(need);
        row.LayoutParameters = new LinearLayout.LayoutParams(MatchParent, WrapContent) { BottomMargin = Dp(2) };
        return row;
    }

    private void Pick(ModNeed need)
    {
        if (need is { State: NeedState.TurnedOff, Installed: { } off }) _page.Toggle(off);
        else if (need.NexusModId is { } id) _page.OpenNexusMod(id);
        else if (need.Installed is { } have) Show(_page.EntryFor(have));
        else if (Uri.TryCreate(need.Url, UriKind.Absolute, out var link) && link.Scheme is "https" or "http") _activity.OpenExternalUrl(need.Url);
        else _activity.OpenExternalUrl("https://www.nexusmods.com/games/stardewvalley/search?keyword=" + Uri.EscapeDataString(need.Name));
    }

    private View ProblemBox(ModProblem problem)
    {
        var danger = _theme.Parse(_theme.Danger);
        var box = new LinearLayout(_activity) { Orientation = Orientation.Horizontal };
        box.SetPadding(Dp(16), Dp(13), Dp(16), Dp(13));
        box.Background = UiKit.RoundedBox(UiKit.WithAlpha(danger, 0.16f), Dp(UiKit.Corner));
        box.AddView(UiKit.Icon(_activity, UiIconKind.Warning, danger, 20), new LinearLayout.LayoutParams(Dp(20), Dp(20)) { RightMargin = Dp(12), TopMargin = Dp(1) });
        var words = new LinearLayout(_activity) { Orientation = Orientation.Vertical };
        words.AddView(UiKit.TitleText(_activity, _theme, problem.Title, 15f));
        var why = UiKit.BodyText(_activity, _theme, problem.Detail, 13f);
        why.SetPadding(0, Dp(3), 0, 0);
        words.AddView(why);
        box.AddView(words, new LinearLayout.LayoutParams(0, WrapContent, 1f));
        box.LayoutParameters = new LinearLayout.LayoutParams(MatchParent, WrapContent) { BottomMargin = Dp(12) };
        return box;
    }

    private static TextView OneLine(TextView tv)
    {
        tv.SetSingleLine(true);
        tv.Ellipsize = TextUtils.TruncateAt.End;
        return tv;
    }

    // ==================== About ====================

    private void FillFacts()
    {
        _facts.RemoveAllViews();
        void Fact(string name, string? value)
        {
            if (string.IsNullOrWhiteSpace(value)) return;
            var label = UiKit.BodyText(_activity, _theme, name, 12f, muted: true);
            label.SetPadding(0, _facts.ChildCount > 0 ? Dp(13) : Dp(3), 0, Dp(1));
            _facts.AddView(label);
            _facts.AddView(UiKit.TitleText(_activity, _theme, value, 14.5f));
        }
        var (mod, nexus) = (_entry.Installed, _entry.Nexus);
        Fact("Made by", _entry.Author);
        Fact("Type", nexus?.Category);
        Fact("Your version", mod?.Version);
        Fact(mod == null ? "Version" : "On Nexus", nexus?.Version);
        if (nexus?.UpdatedAt is { } updated) Fact("Last updated", $"{updated.ToLocalTime():d MMMM yyyy}");
        if (nexus?.Downloads > 0) Fact("Downloads", $"{nexus.Downloads:N0}");
        if (nexus?.Endorsements > 0) Fact("Likes", $"{nexus.Endorsements:N0}");
    }

    private void FillDescription()
    {
        int shown = ++_shown;
        _description.RemoveAllViews();
        var heading = UiKit.TitleText(_activity, _theme, "About this mod", 20f);
        heading.SetPadding(0, 0, 0, Dp(8));
        _description.AddView(heading);
        if (_details == null)
        {
            if (ShortText.Length > 0) _description.AddView(Paragraph(ShortText));
            if (_entry.NexusModId != null)
                _description.AddView(UiKit.BodyText(_activity, _theme,
                    _detailsFailed ? "Nexus didn't send the full description. View on Nexus may still show it." : "Loading the full description...", 13f, muted: true));
            return;
        }

        var source = _details.Description;
        _ = Task.Run(() => ModDescription.Parse(source)
            .Select(b => (Block: b, Text: b.Kind == DescriptionBlockKind.Text ? Html.FromHtml(b.Content, FromHtmlOptions.ModeCompact) : null)).ToList())
            .ContinueWith(t => _activity.RunOnUiThread(() =>
            {
                if (shown != _shown || Handle == IntPtr.Zero || _closing) return;
                while (_description.ChildCount > 1) _description.RemoveViewAt(1);
                if (t.IsFaulted || t.Result.Count == 0) { _description.AddView(Paragraph(ShortText)); return; }
                foreach (var (block, text) in t.Result)
                {
                    if (block.Kind == DescriptionBlockKind.Text) _description.AddView(Paragraph(text));
                    else if (block.Kind == DescriptionBlockKind.Divider) _description.AddView(new View(_activity), new LinearLayout.LayoutParams(MatchParent, Dp(18)));
                    else _description.AddView(InlinePicture(block.Content));
                }
            }));
    }

    private TextView Paragraph(object? text)
    {
        var tv = UiKit.BodyText(_activity, _theme, "", 14f);
        if (text is ISpanned rich) tv.TextFormatted = rich; else tv.Text = text as string ?? "";
        tv.SetTextColor(UiKit.WithAlpha(_theme.Parse(_theme.TextPrimary), 0.88f));
        tv.SetLinkTextColor(_theme.Parse(_theme.Primary));
        tv.SetLineSpacing(0f, 1.32f);
        tv.MovementMethod = Android.Text.Method.LinkMovementMethod.Instance;
        // Setting a movement method makes the text focusable, which would trap the D-pad.
        tv.Focusable = false;
        tv.LongClickable = false;
        tv.SetPadding(0, 0, 0, Dp(12));
        return tv;
    }

    private View InlinePicture(string url)
    {
        var image = new ModImageView(_activity);
        image.SetScaleType(ImageView.ScaleType.FitCenter);
        var lp = new LinearLayout.LayoutParams(MatchParent, Dp(60)) { BottomMargin = Dp(12) };
        image.LayoutParameters = lp;
        image.Loaded = (w, h) =>
        {
            // Small badges stay small, and wide pictures fill the column.
            int shownWidth = Math.Min(_textWidth, (int)(w * Math.Max(1f, _activity.Resources!.DisplayMetrics!.Density * 0.7f)));
            lp.Width = shownWidth;
            lp.Height = Math.Max(1, (int)((long)h * shownWidth / w));
            image.LayoutParameters = lp;
            image.OutlineProvider = shownWidth > Dp(160) ? new RoundedCorners(Dp(UiKit.Corner)) : null;
            image.ClipToOutline = shownWidth > Dp(160);
        };
        image.Failed = () => image.Visibility = ViewStates.Gone;
        image.Load(url, _textWidth);
        return image;
    }

    private async Task LoadDetailsAsync()
    {
        if (_entry.NexusModId is not { } id) return;
        var key = _entry.Key;
        try
        {
            var details = await NexusCatalog.FetchDetailsAsync(id, _closed.Token);
            if (_closing || _entry.NexusModId != id) return;
            _details = details;
            _entry = new ModEntry { Installed = _entry.Installed, Nexus = details.Summary };
        }
        catch (System.OperationCanceledException) when (_closing) { return; }
        catch (Exception ex)
        {
            Android.Util.Log.Warn("ValleyDuo.Mods", $"Details for mod {id} failed: {ex.Message}");
            if (_closing || key != _entry.Key) return;
            _detailsFailed = true;
        }
        if (Handle != IntPtr.Zero) Fill();
    }

    // ==================== Controller ====================

    /// <summary>Puts the cursor back after something it was on went away.</summary>
    public void RestoreCursor(string? key)
    {
        if (_closing) return;
        var stop = _whole ?? UiKit.FindViewByFocusKey(this, key);
        if (stop != null) UiKit.FocusAndScrollIntoView(stop, null);
        else if (UiMotion.RestingY(_scroll) > 0) FocusStop(_description);
        else if (key?.StartsWith("picture:") == true) FocusStrip(_at);
        else FocusStop(_buttons.GetChildAt(0));
    }

    private void FocusStop(View? view)
    {
        if (view == null) return;
        int resting = UiMotion.RestingY(_scroll);
        UiKit.FocusAndScrollIntoView(view, null);
        if (!ReferenceEquals(view.Parent, _needs))
        {
            if (ReferenceEquals(view, _description)) UiMotion.GlideTo(_scroll, resting); // The text decides for itself where to scroll.
            return;
        }
        // A row that was only just made has no place on the page yet.
        if (view.Height == 0) UiMotion.BeforeNextFrame(_needs, () => { if (Handle != IntPtr.Zero && !_closing && view.IsFocused) ShowNeed(view, UiMotion.RestingY(_scroll)); });
        else ShowNeed(view, resting);
    }

    private void ShowNeed(View view, int resting)
    {
        // The first one also shows the heading above it.
        if (ReferenceEquals(Children(_needs).FirstOrDefault(v => v.Focusable), view) && TopOf(view) + view.Height + Dp(20) < _first.Height + _scroll.Height)
        {
            UiMotion.GlideTo(_scroll, _first.Height);
            return;
        }
        int top = TopOf(view) - Dp(24), bottom = TopOf(view) + view.Height + Dp(24);
        if (top < resting) UiMotion.GlideTo(_scroll, Math.Max(_first.Height, top));
        else if (bottom > resting + _scroll.Height) UiMotion.GlideTo(_scroll, bottom - _scroll.Height);
        else UiMotion.GlideTo(_scroll, resting);
    }

    /// <summary>Where a view is on the page, counted from the very top.</summary>
    private int TopOf(View view)
    {
        int top = 0;
        for (var v = view; v != null && !ReferenceEquals(v, _scroll); v = v.Parent as View)
        {
            if (ReferenceEquals(v.Parent, _scroll)) break;
            top += v.Top;
        }
        return top;
    }

    private void FocusStrip(int index)
    {
        _pickedPicture = true; // From here on only the person turns the pictures, or the cursor would move by itself.
        if (_strip.FindViewHolderForAdapterPosition(index)?.ItemView is { } view) { UiKit.FocusAndScrollIntoView(view, null); return; }
        _strip.ScrollToPosition(index);
        _strip.Post(() => { if (!_closing && index == _at && _strip.FindViewHolderForAdapterPosition(index)?.ItemView is { } v) UiKit.FocusAndScrollIntoView(v, null); });
    }

    private void GoToFirst()
    {
        FocusStop(_buttons.GetChildAt(0));
        UiMotion.GlideTo(_scroll, 0);
    }

    private void GoToSecond()
    {
        if (Children(_needs).FirstOrDefault(v => v.Focusable) is { } need) FocusStop(need);
        else UiKit.FocusAndScrollIntoView(_description, null);
        UiMotion.GlideTo(_scroll, _first.Height);
    }

    public bool Move(FocusSearchDirection dir)
    {
        if (_closing) return true;
        bool up = dir == FocusSearchDirection.Up, down = dir == FocusSearchDirection.Down;
        bool left = dir == FocusSearchDirection.Left, right = dir == FocusSearchDirection.Right;
        if (_whole != null)
        {
            if (left || right) TurnPicture(right ? 1 : -1);
            return true;
        }

        var at = FindFocus();
        if (at == null) { RestoreCursor(null); return true; }

        if (ReferenceEquals(at, _back))
        {
            if (down || right) FocusStop(_buttons.GetChildAt(0));
            return true;
        }
        var buttons = Children(_buttons).ToList();
        int button = buttons.IndexOf(at);
        if (button >= 0)
        {
            if (up) UiKit.FocusAndScrollIntoView(_back, null);
            else if (down) GoToSecond();
            else if (left && button > 0) FocusStop(buttons[button - 1]);
            else if (right && button < buttons.Count - 1) FocusStop(buttons[button + 1]);
            else if (right && _strip.Visibility == ViewStates.Visible) FocusStrip(_at);
            return true;
        }
        if (ReferenceEquals(at.Parent, _strip))
        {
            if (up) UiKit.FocusAndScrollIntoView(_back, null);
            else if (down) GoToSecond();
            else if (left && _at == 0) FocusStop(buttons.LastOrDefault());
            else if (left || right)
                TurnPicture(right ? 1 : -1);
            return true;
        }

        var needs = Children(_needs).Where(v => v.Focusable).ToList();
        int need = needs.IndexOf(at);
        if (need >= 0)
        {
            if (up && need == 0) GoToFirst();
            else if (up) FocusStop(needs[need - 1]);
            else if (down && need < needs.Count - 1) FocusStop(needs[need + 1]);
            else if (down) UiKit.FocusAndScrollIntoView(_description, null); // Glides to the start of the text.
            return true;
        }

        // Reading. Most of a screen at a time, with a few lines of the last one left to hold on to.
        int resting = UiMotion.RestingY(_scroll), step = (int)(_scroll.Height * 0.55f);
        if (down) UiMotion.GlideTo(_scroll, resting + step);
        else if (up && needs.LastOrDefault() is { } last && TopOf(last) + last.Height > resting - Dp(24)) FocusStop(last);
        else if (up && resting <= _first.Height) GoToFirst();
        else if (up) UiMotion.GlideTo(_scroll, Math.Max(_first.Height, resting - step));
        return true;
    }

    private static IEnumerable<View> Children(ViewGroup group) => Enumerable.Range(0, group.ChildCount).Select(i => group.GetChildAt(i)!);

    // ==================== The strip of pictures ====================

    private sealed class StripLayout : LinearLayoutManager
    {
        public StripLayout(Context ctx) : base(ctx, Horizontal, false) { }

        // ShowPicture does the scrolling.
        public override bool RequestChildRectangleOnScreen(RecyclerView parent, View child, Rect rect, bool immediate, bool focusedChildVisible) => false;
        public override bool OnRequestChildFocus(RecyclerView parent, RecyclerView.State state, View child, View? focused) => true;
    }

    private sealed class SmallPicture : FrameLayout
    {
        public ModImageView Image { get; }

        public SmallPicture(Context ctx) : base(ctx)
        {
            Focusable = Clickable = true;
            DescendantFocusability = DescendantFocusability.BlockDescendants;
            UiKit.DisableSystemFocusWash(this);
            Background = UiKit.RoundedBox(Color.Argb(110, 20, 22, 28), UiKit.Dp(ctx, 8));
            ClipToOutline = true;
            var ring = new StateListDrawable();
            ring.AddState(new[] { Android.Resource.Attribute.StateFocused }, UiKit.RoundedBox(Color.Transparent, UiKit.Dp(ctx, 8), Color.White, UiKit.Dp(ctx, 2.5f)));
            ring.AddState(Array.Empty<int>(), new ColorDrawable(Color.Transparent));
            Foreground = ring;
            Image = new ModImageView(ctx);
            Image.SetScaleType(ImageView.ScaleType.CenterCrop);
            AddView(Image, new LayoutParams(MatchParent, MatchParent));
        }
    }

    private sealed class SmallPictureHolder : RecyclerView.ViewHolder
    {
        public SmallPictureHolder(View v) : base(v) { }
    }

    private sealed class StripAdapter : RecyclerView.Adapter
    {
        private readonly ModPreview _owner;

        public StripAdapter(ModPreview owner)
        {
            _owner = owner;
            HasStableIds = true;
        }

        public override int ItemCount => _owner._pictures.Count;
        public override long GetItemId(int position) => position;

        public void Mark(int position) => NotifyItemChanged(position, "picked");

        public override RecyclerView.ViewHolder OnCreateViewHolder(ViewGroup parent, int viewType)
        {
            var ctx = parent.Context!;
            int gap = UiKit.Dp(ctx, 4);
            var view = new SmallPicture(ctx) { LayoutParameters = new RecyclerView.LayoutParams(UiKit.Dp(ctx, 84), UiKit.Dp(ctx, 47)) { LeftMargin = gap, RightMargin = gap, TopMargin = UiKit.Dp(ctx, 8) } };
            var holder = new SmallPictureHolder(view);
            view.Click += (_, _) =>
            {
                int at = holder.BindingAdapterPosition;
                if (at < 0) return;
                if (at == _owner._at) _owner.OpenWhole(); else _owner.ShowPicture(at, picked: true);
            };
            return holder;
        }

        public override void OnBindViewHolder(RecyclerView.ViewHolder holder, int position)
        {
            var view = (SmallPicture)holder.ItemView;
            var url = _owner._pictures[position];
            view.Image.Load(_owner._details?.Thumbnails.GetValueOrDefault(url) ?? url, UiKit.Dp(view.Context!, 84));
            view.Alpha = position == _owner._at ? 1f : 0.55f;
            view.ContentDescription = $"Picture {position + 1} of {_owner._pictures.Count}";
            UiKit.SetFocusKey(view, $"picture:{position}");
        }
    }

    // ==================== The banner ====================

    private sealed class RoundedCorners : ViewOutlineProvider
    {
        private readonly float _radius;
        public RoundedCorners(float radius) => _radius = radius;
        public override void GetOutline(View? view, Outline? outline) => outline?.SetRoundRect(0, 0, view!.Width, view.Height, _radius);
    }

    /// <summary>
    /// Shows its pictures anywhere between the size of a card's cover and the whole screen. It scales evenly and cuts
    /// off what doesn't fit, which matches how the card shows the same picture, so the two line up exactly.
    /// </summary>
    private sealed class Banner : FrameLayout
    {
        private readonly Window _window = new();
        private float _progress = 1f, _startX, _startY, _startScale = 1f, _startWidth, _startHeight;
        private bool _fromCard;

        /// <summary>Holds the pictures. Scrolling zooms this, apart from the banner's own movement.</summary>
        public FrameLayout Zoom { get; }

        public Banner(Context ctx) : base(ctx)
        {
            Focusable = false;
            OutlineProvider = _window;
            ClipToOutline = true;
            Zoom = new FrameLayout(ctx) { Focusable = false };
            base.AddView(Zoom, new LayoutParams(MatchParent, MatchParent));
        }

        public override void AddView(View? child, ViewGroup.LayoutParams? lp)
        {
            if (Zoom == null) base.AddView(child, lp); else Zoom.AddView(child, lp);
        }

        public void StartFrom(ModCard? card)
        {
            var cover = card?.Cover;
            _fromCard = cover is { Width: > 0, Height: > 0 } && Width > 0;
            if (!_fromCard) return;
            int[] from = new int[2], here = new int[2];
            // Not GetLocationInWindow of the cover itself: a focused card is a little larger than its place in the list.
            card!.GetLocationInWindow(from);
            ((View)Parent!).GetLocationInWindow(here);
            float grown = card.ScaleX;
            _startScale = Math.Max(cover!.Width * grown / Width, cover.Height * grown / Height);
            _startX = from[0] - here[0] + (cover.Left + cover.Width / 2f) * grown - Width / 2f;
            _startY = from[1] - here[1] + (cover.Top + cover.Height / 2f) * grown - Height / 2f;
            _startWidth = cover.Width * grown / _startScale;
            _startHeight = cover.Height * grown / _startScale;
        }

        public float Progress
        {
            get => _progress;
            set
            {
                _progress = value;
                float left = 1f - value;
                if (!_fromCard)
                {
                    Alpha = value;
                    ScaleX = ScaleY = 1f + 0.05f * left;
                    return;
                }
                float scale = _startScale + (1f - _startScale) * value;
                ScaleX = ScaleY = scale;
                TranslationX = _startX * left;
                TranslationY = _startY * left;
                _window.Width = Width + (_startWidth - Width) * left;
                _window.Height = Height + (_startHeight - Height) * left;
                _window.Radius = UiKit.Dp(Context!, UiKit.Corner) * Math.Min(1f, left * 4f) / scale;
                InvalidateOutline();
            }
        }

        private sealed class Window : ViewOutlineProvider
        {
            public float Width, Height, Radius;

            public override void GetOutline(View? view, Outline? outline)
            {
                if (view == null || outline == null) return;
                float w = Width > 0 ? Width : view.Width, h = Height > 0 ? Height : view.Height;
                int x = (int)((view.Width - w) / 2), y = (int)((view.Height - h) / 2);
                outline.SetRoundRect(x, y, view.Width - x, view.Height - y, Radius);
            }
        }
    }
}
