using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Android.Animation;
using Android.Content;
using Android.Graphics;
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
/// The panel that a card grows into: pictures, why the mod won't work (only if it won't), what it needs,
/// and the full description. Closing shrinks it back into the same card.
/// </summary>
public sealed class ModPreview : FrameLayout
{
    private readonly ModsView _page;
    private readonly MainActivity _activity;
    private readonly ValleyTheme _theme;
    private readonly View _scrim;
    private readonly RevealPanel _panel;
    private readonly Stack<ModEntry> _history = new();
    private readonly CancellationTokenSource _closed = new();

    private ModEntry _entry;
    private NexusModDetails? _details;
    private bool _detailsFailed;
    private bool _closing;
    private ValueAnimator? _animator;
    private int _shown;

    private RecyclerView _pictures = null!;
    private PictureAdapter _pictureAdapter = null!;
    private TextView _counter = null!;
    private TextView _letter = null!;
    private ModImageView _standIn = null!;
    private LinearLayout _buttons = null!;
    private ScrollView _reader = null!;
    private LinearLayout _facts = null!;
    private LinearLayout _notes = null!;
    private LinearLayout _description = null!;
    private int _picture;

    public ModPreview(ModsView page, ValleyTheme theme, ModEntry entry, ModCard? card) : base(page.Activity)
    {
        _page = page;
        _activity = page.Activity;
        _theme = theme;
        _entry = entry;

        _scrim = new View(_activity) { Alpha = 0f };
        _scrim.SetBackgroundColor(Color.Argb(theme.IsDark ? 175 : 120, 0, 0, 0));
        _scrim.Click += (_, _) => Close();
        _scrim.Focusable = false;
        AddView(_scrim, new LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));

        _panel = new RevealPanel(_activity, theme) { Visibility = ViewStates.Invisible };
        AddView(_panel, new LayoutParams(10, 10, GravityFlags.Center));

        // The panel's size depends on the page, which has been laid out by the time this runs.
        page.Post(() =>
        {
            if (Handle == IntPtr.Zero || _closing || page.Width == 0) return;
            bool wide = page.Width > page.Height;
            int w = Math.Min((int)(page.Width * (wide ? 0.8f : 0.92f)), Dp(wide ? 720 : 480));
            int h = Math.Min((int)(page.Height * (wide ? 0.82f : 0.8f)), Dp(wide ? 400 : 680));
            _panel.LayoutParameters = new LayoutParams(w, h, GravityFlags.Center);
            BuildFrame(wide, w);
            Fill();
            _panel.Post(() => Open(card));
        });
    }

    private int Dp(float v) => UiKit.Dp(_activity, v);

    // ==================== Opening and closing ====================

    private void Open(ModCard? card)
    {
        if (Handle == IntPtr.Zero || _closing) return;
        _panel.StartFrom(card);
        if (card != null) card.Alpha = 0f;
        _panel.Visibility = ViewStates.Visible;
        FocusStop(_buttons.GetChildAt(0));
        Animate(0f, 1f, 300, () =>
        {
            _panel.Settle();
            if (card != null) card.Alpha = 1f;
            _ = LoadDetailsAsync();
        });
    }

    public void Back()
    {
        if (_history.Count == 0) { Close(); return; }
        ShowEntry(_history.Pop());
    }

    public void Close()
    {
        if (_closing) return;
        _closing = true;
        _closed.Cancel();
        var card = _page.FindCard(_entry.Key);
        _panel.StartFrom(card);
        if (card != null) card.Alpha = 0f;
        float from = _animator?.IsRunning == true ? _panel.Progress : 1f;
        Animate(from, 0f, 220, () =>
        {
            if (card != null) card.Alpha = 1f;
            _page.PreviewClosed(this);
        });
    }

    private void Animate(float from, float to, int ms, Action done)
    {
        _animator?.Cancel();
        var run = _animator = ValueAnimator.OfFloat(from, to)!;
        run.SetDuration(ms);
        run.SetInterpolator(new PathInterpolator(0.2f, 0f, 0f, 1f));
        run.Update += (_, e) =>
        {
            float p = (float)e.Animation!.AnimatedValue!;
            _scrim.Alpha = p;
            _panel.Progress = p;
        };
        run.AnimationEnd += (_, _) => { if (_animator == run) done(); };
        _panel.Progress = from;
        run.Start();
    }

    protected override void OnDetachedFromWindow()
    {
        base.OnDetachedFromWindow();
        _closed.Cancel();
        _animator?.Cancel();
    }

    /// <summary>Follows a required mod to its own preview. Back returns to this one.</summary>
    public void Show(ModEntry entry)
    {
        if (_buttons == null) return; // Still being built.
        _history.Push(_entry);
        ShowEntry(entry);
    }

    private void ShowEntry(ModEntry entry)
    {
        _entry = entry;
        _details = null;
        _detailsFailed = false;
        _picture = 0;
        _reader.ScrollTo(0, 0);
        Fill();
        FocusStop(_buttons.GetChildAt(0));
        _panel.Content.Alpha = 0f;
        _panel.Content.Animate()?.Alpha(1f).SetDuration(180).Start();
        _ = LoadDetailsAsync();
    }

    public void InstalledModsChanged()
    {
        if (_closing || _buttons == null) return;
        if (_entry.Installed != null && _page.FindInstalled(_entry) == null && _entry.Nexus == null) { Close(); return; }
        _entry = new ModEntry { Installed = _page.FindInstalled(_entry), Nexus = _entry.Nexus };
        FillButtons();
        FillNotes();
    }

    public void DownloadChanged()
    {
        if (_closing || _entry.NexusModId is not { } id || _buttons?.GetChildAt(0) is not Button first) return;
        // Changing the label is enough while it runs. Building the buttons again on every percent would drop focus.
        if (ModDownloads.ProgressOf(id) is { } text) first.Text = text;
        else FillButtons();
    }

    // ==================== Layout ====================

    private void BuildFrame(bool wide, int width)
    {
        var frame = _panel.Content;
        frame.Orientation = wide ? Orientation.Horizontal : Orientation.Vertical;

        var left = new LinearLayout(_activity) { Orientation = Orientation.Vertical };
        int leftWidth = wide ? (int)(width * 0.46f) : width;

        var gallery = new FrameLayout(_activity) { Focusable = true, Clickable = true, ContentDescription = "Pictures" };
        gallery.DescendantFocusability = DescendantFocusability.BlockDescendants;
        UiKit.DisableSystemFocusWash(gallery);
        gallery.SetBackgroundColor(_theme.Parse(_theme.SurfaceElevated));
        gallery.Foreground = FocusRing(0);
        gallery.Click += (_, _) => TurnPicture(1, wrap: true);
        // Until the first full-size picture arrives, show the card's own cover, or a letter when there is none.
        _letter = new TextView(_activity) { TextSize = 46f, Gravity = GravityFlags.Center };
        _letter.SetTypeface(Typeface.DefaultBold, TypefaceStyle.Bold);
        _letter.SetTextColor(UiKit.BlendColors(_theme.Parse(_theme.SurfaceElevated), _theme.Parse(_theme.TextMuted), 0.55f));
        gallery.AddView(_letter, new LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));
        _standIn = new ModImageView(_activity);
        _standIn.SetScaleType(ImageView.ScaleType.FitCenter);
        _standIn.Loaded = (_, _) => _letter.Visibility = ViewStates.Invisible;
        gallery.AddView(_standIn, new LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));
        _pictures = new RecyclerView(_activity) { HorizontalScrollBarEnabled = false, Focusable = false };
        _pictures.SetLayoutManager(new LinearLayoutManager(_activity, LinearLayoutManager.Horizontal, false));
        _pictures.SetItemAnimator(null);
        _pictureAdapter = new PictureAdapter(leftWidth, () =>
        {
            _letter.Visibility = ViewStates.Invisible;
            _standIn.Visibility = ViewStates.Invisible;
        });
        _pictures.SetAdapter(_pictureAdapter);
        new PagerSnapHelper().AttachToRecyclerView(_pictures);
        _pictures.AddOnScrollListener(new PageListener(this));
        gallery.AddView(_pictures, new LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));
        _counter = UiKit.Pill(_activity, "", Color.Argb(190, 10, 12, 16), Color.White);
        gallery.AddView(_counter, new LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent, GravityFlags.Bottom | GravityFlags.End) { RightMargin = Dp(10), BottomMargin = Dp(10) });

        _facts = new LinearLayout(_activity) { Orientation = Orientation.Horizontal };
        _facts.SetGravity(GravityFlags.CenterVertical);
        _facts.SetPadding(Dp(16), Dp(10), Dp(16), Dp(2));

        _buttons = new LinearLayout(_activity) { Orientation = wide ? Orientation.Vertical : Orientation.Horizontal };
        _buttons.SetPadding(Dp(14), Dp(8), Dp(14), Dp(14));

        _reader = new ScrollView(_activity)
        {
            VerticalScrollBarEnabled = false,
            VerticalFadingEdgeEnabled = true,
            Focusable = true,
            DescendantFocusability = DescendantFocusability.AfterDescendants,
            OverScrollMode = OverScrollMode.Never
        };
        UiKit.DisableSystemFocusWash(_reader);
        _reader.SetFadingEdgeLength(Dp(28));
        var text = new LinearLayout(_activity) { Orientation = Orientation.Vertical };
        text.SetPadding(Dp(18), Dp(18), Dp(18), Dp(28));
        _reader.AddView(text);
        _notes = new LinearLayout(_activity) { Orientation = Orientation.Vertical };
        _description = new LinearLayout(_activity) { Orientation = Orientation.Vertical };
        text.AddView(_notes);
        text.AddView(_description);

        if (wide)
        {
            left.AddView(gallery, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, 0, 1f));
            left.AddView(_facts);
            left.AddView(_buttons);
            frame.AddView(left, new LinearLayout.LayoutParams(leftWidth, ViewGroup.LayoutParams.MatchParent));
            frame.AddView(_reader, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.MatchParent, 1f));
        }
        else
        {
            frame.AddView(gallery, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, width * 9 / 16));
            frame.AddView(_facts);
            frame.AddView(_reader, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, 0, 1f));
            frame.AddView(_buttons);
        }
        _gallery = gallery;
        _wide = wide;
    }

    private View _gallery = null!;
    private bool _wide;

    private Android.Graphics.Drawables.Drawable FocusRing(float radius)
    {
        var ring = new Android.Graphics.Drawables.StateListDrawable();
        ring.AddState(new[] { Android.Resource.Attribute.StateFocused }, UiKit.RoundedBox(Color.Transparent, Dp(radius), _theme.Parse(_theme.Primary), Dp(2.5f)));
        ring.AddState(Array.Empty<int>(), new Android.Graphics.Drawables.ColorDrawable(Color.Transparent));
        return ring;
    }

    // ==================== Content ====================

    private void Fill()
    {
        var pictures = _details?.Images.Count > 0 ? _details.Images
            : _entry.Nexus?.PictureUrl is { Length: > 0 } cover ? new List<string> { cover } : new List<string>();
        if (_pictureAdapter.Show(pictures, _entry.Name))
        {
            _letter.Text = _entry.Name.Length > 0 ? _entry.Name[..1].ToUpperInvariant() : "";
            _letter.Visibility = _standIn.Visibility = ViewStates.Visible;
            _standIn.Load(ModCard.CoverUrl(_entry.Nexus), _page.CoverWidth);
        }
        _pictures.ScrollToPosition(Math.Min(_picture, Math.Max(0, pictures.Count - 1)));
        UpdateCounter();
        FillFacts();
        FillButtons();
        FillNotes();
        FillDescription();
    }

    private void FillFacts()
    {
        _facts.RemoveAllViews();
        void Fact(UiIconKind? icon, string text)
        {
            var tv = UiKit.BodyText(_activity, _theme, text, 11.5f);
            tv.SetSingleLine(true);
            if (icon != null)
            {
                tv.SetCompoundDrawables(UiIcons.Create(_activity, icon.Value, _theme.Parse(_theme.TextSecondary), 13), null, null, null);
                tv.CompoundDrawablePadding = Dp(5);
            }
            tv.SetPadding(0, 0, Dp(14), 0);
            _facts.AddView(tv);
        }
        var nexus = _entry.Nexus;
        if (nexus?.Downloads > 0) Fact(UiIconKind.Download, ModCard.FormatCount(nexus.Downloads));
        if (nexus?.Endorsements > 0) Fact(UiIconKind.Heart, ModCard.FormatCount(nexus.Endorsements));
        if (nexus?.UpdatedAt is { } updated) Fact(null, $"Updated {updated.ToLocalTime():MMM yyyy}");
        _facts.Visibility = _facts.ChildCount > 0 ? ViewStates.Visible : ViewStates.Gone;
    }

    private void FillButtons()
    {
        int focused = Enumerable.Range(0, _buttons.ChildCount).FirstOrDefault(i => _buttons.GetChildAt(i)!.IsFocused, -1);
        _buttons.RemoveAllViews();
        var mod = _entry.Installed;
        var row = _buttons;

        void Add(string text, Action onClick, bool primary = false, bool danger = false)
        {
            var button = primary ? UiKit.PrimaryButton(_activity, _theme, text, onClick) : UiKit.SecondaryButton(_activity, _theme, text, onClick, danger);
            button.SetSingleLine(true);
            var lp = _wide
                ? new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, Dp(40)) { TopMargin = row.ChildCount > 0 ? Dp(7) : 0 }
                : new LinearLayout.LayoutParams(0, Dp(42), 1f) { LeftMargin = row.ChildCount > 0 ? Dp(8) : 0 };
            row.AddView(button, lp);
        }

        bool update = mod != null && !string.IsNullOrEmpty(mod.AvailableUpdateVersion);
        if (_entry.NexusModId is { } id && (mod == null || update))
        {
            var progress = ModDownloads.ProgressOf(id);
            Add(progress ?? (update ? $"Update to {mod!.AvailableUpdateVersion}" : "Download"),
                () => { if (ModDownloads.ProgressOf(id) == null) ModDownloads.Choose(_page, id, _entry.Name); }, primary: true);
        }
        if (mod != null)
        {
            bool bundled = mod.UniqueId.Equals("Cordless.ValleyDuo", StringComparison.OrdinalIgnoreCase);
            Add(mod.IsEnabled ? "Turn off" : "Turn on", () => _page.Toggle(mod), primary: !update);
            if (!bundled) Add("Remove", () => ConfirmRemove(mod), danger: true);
        }
        if (_entry.NexusModId is { } page && (mod == null || !_wide || !update))
            Add("View on Nexus", () => _activity.OpenExternalUrl($"https://www.nexusmods.com/stardewvalley/mods/{page}"));

        if (focused >= 0) FocusStop(_buttons.GetChildAt(Math.Min(focused, _buttons.ChildCount - 1)));
    }

    private void ConfirmRemove(InstalledModInfo mod)
        => UiKit.ShowConfirmModal(_activity, $"Remove {mod.Name}?", "The mod and its settings will be deleted from this device.", "Remove", () =>
        {
            try { ModManagerService.DeleteMod(mod); }
            catch (Exception ex) { _activity.ShowToast($"Couldn't remove {mod.Name}: {ex.Message}"); }
            _page.Reload();
        }, danger: true);

    private void FillNotes()
    {
        var focusedKey = UiKit.GetFocusKey(FindFocus());
        _notes.RemoveAllViews();
        var mod = _entry.Installed;
        var nexus = _entry.Nexus;

        var title = UiKit.TitleText(_activity, _theme, _entry.Name, 18f);
        _notes.AddView(title);
        var line = string.Join("   ", new[]
        {
            _entry.Author.Length > 0 ? $"by {_entry.Author}" : "",
            (mod?.Version ?? nexus?.Version) is { Length: > 0 } v ? $"v{v}" : "",
            nexus?.Category ?? ""
        }.Where(s => s.Length > 0));
        var sub = UiKit.BodyText(_activity, _theme, line, 12f, muted: true);
        sub.SetPadding(0, Dp(3), 0, Dp(10));
        _notes.AddView(sub);

        var problems = mod?.Problems.ToList() ?? new List<ModProblem>();
        var requirements = Requirements();
        if (mod == null && nexus != null)
        {
            if (NexusCatalog.FindKnownProblem(nexus, ModManagerService.KnownStatuses) is { } known) problems.Add(known);
            foreach (var r in requirements.Where(r => r.Installed?.Problems.Count > 0))
                problems.Add(new ModProblem($"Needs {r.Name}, which won't load", $"Your copy of {r.Name} has a problem of its own: {r.Installed!.Problems[0].Detail}"));
        }
        foreach (var problem in problems) _notes.AddView(ProblemBox(problem));

        if (nexus?.UpdatedAt is { } updated && updated < NexusCatalog.Game16Release && problems.Count == 0)
            _notes.AddView(Quiet($"Last updated {updated:MMMM yyyy}, before Stardew Valley 1.6, so it may not work with your game."));

        if (requirements.Count > 0)
        {
            int missing = requirements.Count(r => !r.Met);
            var heading = UiKit.TitleText(_activity, _theme, missing == 0 ? "Needs these mods" : $"Needs these mods ({missing} missing or off)", 13f);
            heading.SetPadding(0, Dp(6), 0, Dp(6));
            _notes.AddView(heading);
            foreach (var r in requirements) _notes.AddView(RequirementRow(r));
        }
        if (focusedKey != null && UiKit.FindViewByFocusKey(_notes, focusedKey) is { } again) FocusStop(again);
    }

    private sealed record Need(string Name, string State, bool Met, int? NexusModId, InstalledModInfo? Installed);

    private List<Need> Requirements()
    {
        if (_entry.Installed is { } mod)
            return mod.Requirements.Select(r => new Need(r.Name, r.State switch
            {
                RequirementState.Missing => "Not installed",
                RequirementState.TurnedOff => "Turned off",
                RequirementState.TooOld => $"Update needed: {r.MinimumVersion} or newer",
                _ => "Installed"
            }, r.IsMet, r.NexusModId ?? NexusIdFor(r.Name), null)).ToList();

        return (_details?.Requirements ?? _entry.Nexus?.Requirements ?? new()).Select(r =>
        {
            var have = r.ModId is { } id ? _page.FindInstalled(id) : null;
            var state = have == null ? (r.ModId == null ? "Outside Nexus" : "Not installed") : have.IsEnabled ? "Installed" : "Turned off";
            return new Need(r.Name, r.Notes.Length > 0 ? $"{state}. {r.Notes}" : state, have?.IsEnabled == true, r.ModId, have);
        }).ToList();
    }

    /// <summary>Manifests name required mods by an internal ID, so use the Nexus page's own list to find where to get them.</summary>
    private int? NexusIdFor(string name)
        => (_details?.Requirements ?? _entry.Nexus?.Requirements)?.FirstOrDefault(r => Plain(r.Name) == Plain(name))?.ModId;

    private static string Plain(string s) => new(s.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());

    private View ProblemBox(ModProblem problem)
    {
        var danger = _theme.Parse(_theme.Danger);
        var box = new LinearLayout(_activity) { Orientation = Orientation.Horizontal };
        box.SetPadding(Dp(12), Dp(11), Dp(12), Dp(11));
        box.Background = UiKit.RoundedBox(UiKit.BlendColors(_theme.Parse(_theme.Surface), danger, 0.13f), Dp(UiKit.Corner));
        var icon = new ImageView(_activity);
        icon.SetImageDrawable(UiIcons.Create(_activity, UiIconKind.Warning, danger, 16));
        box.AddView(icon, new LinearLayout.LayoutParams(Dp(16), Dp(16)) { RightMargin = Dp(10), TopMargin = Dp(1) });
        var words = new LinearLayout(_activity) { Orientation = Orientation.Vertical };
        words.AddView(UiKit.TitleText(_activity, _theme, problem.Title, 13f));
        var why = UiKit.BodyText(_activity, _theme, problem.Detail, 12.5f);
        why.SetPadding(0, Dp(3), 0, 0);
        words.AddView(why);
        box.AddView(words, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
        box.LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent) { BottomMargin = Dp(8) };
        return box;
    }

    private View RequirementRow(Need need)
    {
        var row = new LinearLayout(_activity) { Orientation = Orientation.Horizontal };
        row.SetGravity(GravityFlags.CenterVertical);
        row.SetPadding(Dp(12), Dp(9), Dp(12), Dp(9));
        var fill = _theme.Parse(_theme.SurfaceElevated);
        var primary = _theme.Parse(_theme.Primary);
        row.Background = UiKit.FocusableStateBox(fill, UiKit.BlendColors(fill, primary, 0.1f), Color.Transparent, primary, Dp(UiKit.Corner), 0, Dp(2.2f), Color.Transparent);
        var name = UiKit.TitleText(_activity, _theme, need.Name, 12.5f);
        row.AddView(name, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
        var state = UiKit.BodyText(_activity, _theme, need.State, 11.5f);
        state.SetTextColor(_theme.Parse(need.Met ? _theme.Success : _theme.Warning));
        state.SetPadding(Dp(10), 0, 0, 0);
        state.SetMaxWidth(Dp(170));
        row.AddView(state);

        row.Focusable = row.Clickable = true;
        UiKit.DisableSystemFocusWash(row);
        UiKit.SetFocusKey(row, "need:" + need.Name);
        row.Click += (_, _) =>
        {
            if (need.NexusModId is { } id) _page.OpenNexusMod(id);
            else if (_page.FindInstalled(new ModEntry { Installed = need.Installed }) is { } have) Show(_page.EntryFor(have));
            else _activity.OpenExternalUrl("https://www.nexusmods.com/games/stardewvalley/search?keyword=" + Uri.EscapeDataString(need.Name));
        };
        row.LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent) { BottomMargin = Dp(6) };
        return row;
    }

    private TextView Quiet(string text)
    {
        var tv = UiKit.BodyText(_activity, _theme, text, 12.5f, muted: true);
        tv.SetPadding(0, Dp(4), 0, Dp(8));
        return tv;
    }

    private void FillDescription()
    {
        _shown++;
        _description.RemoveAllViews();
        var shortText = _entry.Nexus?.Summary is { Length: > 0 } s ? s : _entry.Installed?.Description ?? "";
        if (_details == null)
        {
            if (shortText.Length > 0) _description.AddView(Paragraph(shortText));
            if (_entry.NexusModId != null)
                _description.AddView(Quiet(_detailsFailed ? "Couldn't load the full description. Check your internet connection and open this mod again." : "Loading the full description..."));
            return;
        }

        int shown = _shown;
        _ = Task.Run(() => ModDescription.Parse(_details.Description)
            .Select(b => (Block: b, Text: b.Kind == DescriptionBlockKind.Text ? Html.FromHtml(b.Content, FromHtmlOptions.ModeCompact) : null)).ToList())
            .ContinueWith(t => _activity.RunOnUiThread(() =>
            {
                if (shown != _shown || Handle == IntPtr.Zero || _closing) return;
                _description.RemoveAllViews();
                if (t.IsFaulted || t.Result.Count == 0) { _description.AddView(Paragraph(shortText)); return; }
                foreach (var (block, text) in t.Result)
                {
                    if (block.Kind == DescriptionBlockKind.Text) _description.AddView(Paragraph(text));
                    else if (block.Kind == DescriptionBlockKind.Divider)
                    {
                        var rule = new View(_activity);
                        rule.SetBackgroundColor(_theme.Parse(_theme.Border));
                        _description.AddView(rule, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, Math.Max(1, Dp(1))) { TopMargin = Dp(8), BottomMargin = Dp(12) });
                    }
                    else _description.AddView(InlinePicture(block.Content));
                }
                _description.Alpha = 0f;
                _description.Animate()?.Alpha(1f).SetDuration(160).Start();
            }));
    }

    private TextView Paragraph(object? text)
    {
        var tv = UiKit.BodyText(_activity, _theme, "", 13f);
        if (text is ISpanned rich) tv.TextFormatted = rich; else tv.Text = text as string ?? "";
        tv.SetTextColor(_theme.Parse(_theme.TextPrimary));
        tv.SetLinkTextColor(_theme.Parse(_theme.Primary));
        tv.SetLineSpacing(0f, 1.28f);
        tv.MovementMethod = Android.Text.Method.LinkMovementMethod.Instance;
        // Setting a movement method makes the text focusable, which would trap the D-pad.
        tv.Focusable = false;
        tv.LongClickable = false;
        tv.SetPadding(0, 0, 0, Dp(10));
        return tv;
    }

    private View InlinePicture(string url)
    {
        int width = Math.Max(200, _reader.Width - Dp(36));
        var image = new ModImageView(_activity);
        image.SetScaleType(ImageView.ScaleType.FitStart);
        var lp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, Dp(60)) { BottomMargin = Dp(10) };
        image.LayoutParameters = lp;
        image.Loaded = (w, h) =>
        {
            // Small badges stay small, and wide pictures fill the column.
            int shownWidth = Math.Min(width, (int)(w * Math.Max(1f, _activity.Resources!.DisplayMetrics!.Density * 0.7f)));
            lp.Width = shownWidth;
            lp.Height = Math.Max(1, (int)((long)h * shownWidth / w));
            image.LayoutParameters = lp;
        };
        image.Failed = () => image.Visibility = ViewStates.Gone;
        image.Load(url, width);
        return image;
    }

    private async Task LoadDetailsAsync()
    {
        if (_entry.NexusModId is not { } id) return;
        var entry = _entry;
        try
        {
            var details = await NexusCatalog.FetchDetailsAsync(id, _closed.Token);
            if (_closing || entry != _entry && entry.Key != _entry.Key) return;
            _details = details;
            _entry = new ModEntry { Installed = _entry.Installed, Nexus = details.Summary };
        }
        catch (System.OperationCanceledException) when (_closing) { return; }
        catch (Exception ex)
        {
            Android.Util.Log.Warn("ValleyDuo.Mods", $"Details for mod {id} failed: {ex.Message}");
            if (_closing || entry.Key != _entry.Key) return;
            _detailsFailed = true;
        }
        if (Handle != IntPtr.Zero) Fill();
    }

    // ==================== Pictures ====================

    public void TurnPicture(int by, bool wrap = false)
    {
        int count = _pictureAdapter?.ItemCount ?? 0;
        if (count < 2) return;
        int next = _picture + by;
        if (wrap) next = (next + count) % count;
        if (next < 0 || next >= count) return;
        if (Math.Abs(next - _picture) > 1) _pictures.ScrollToPosition(next); else _pictures.SmoothScrollToPosition(next);
        _picture = next;
        UpdateCounter();
    }

    private void UpdateCounter()
    {
        int count = _pictureAdapter.ItemCount;
        _counter.Text = $"{Math.Min(_picture + 1, count)} / {count}";
        _counter.Visibility = count > 1 ? ViewStates.Visible : ViewStates.Gone;
    }

    private sealed class PageListener : RecyclerView.OnScrollListener
    {
        private readonly ModPreview _owner;
        public PageListener(ModPreview owner) => _owner = owner;

        public override void OnScrollStateChanged(RecyclerView recyclerView, int newState)
        {
            if (newState != RecyclerView.ScrollStateIdle) return;
            int at = ((LinearLayoutManager)recyclerView.GetLayoutManager()!).FindFirstCompletelyVisibleItemPosition();
            if (at < 0 || at == _owner._picture) return;
            _owner._picture = at;
            _owner.UpdateCounter();
        }
    }

    private sealed class PictureHolder : RecyclerView.ViewHolder
    {
        public PictureHolder(View v) : base(v) { }
    }

    private sealed class PictureAdapter : RecyclerView.Adapter
    {
        private readonly int _width;
        private List<string> _urls = new();
        private string _name = "";

        private readonly Action _loaded;

        public PictureAdapter(int width, Action loaded)
        {
            _width = width;
            _loaded = loaded;
        }

        public override int ItemCount => _urls.Count;

        /// <returns>Whether this started a new set of pictures, instead of adding to the one on screen.</returns>
        public bool Show(List<string> urls, string name)
        {
            bool newMod = name != _name;
            _name = name;
            // The cover is already on screen when the rest of the pictures arrive, so leave it alone.
            bool grew = _urls.Count > 0 && urls.Count > _urls.Count && _urls.SequenceEqual(urls.Take(_urls.Count));
            int had = _urls.Count;
            if (_urls.SequenceEqual(urls)) return newMod;
            _urls = urls.ToList();
            if (grew) NotifyItemRangeInserted(had, urls.Count - had); else NotifyDataSetChanged();
            return newMod;
        }

        public override RecyclerView.ViewHolder OnCreateViewHolder(ViewGroup parent, int viewType)
        {
            var image = new ModImageView(parent.Context!) { LayoutParameters = new RecyclerView.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent) };
            image.SetScaleType(ImageView.ScaleType.FitCenter);
            image.Loaded = (_, _) => _loaded();
            return new PictureHolder(image);
        }

        public override void OnBindViewHolder(RecyclerView.ViewHolder holder, int position)
        {
            var image = (ModImageView)holder.ItemView;
            image.ContentDescription = $"{_name}, picture {position + 1} of {_urls.Count}";
            image.Load(_urls[position], _width);
        }
    }

    // ==================== Controller ====================

    private void FocusStop(View? view)
    {
        if (view == null) return;
        UiKit.FocusAndScrollIntoView(view, null);
        if (!ReferenceEquals(view.Parent, _notes)) return;
        int room = Dp(24);
        if (view.Top - room < _reader.ScrollY) _reader.SmoothScrollTo(0, Math.Max(0, view.Top - room));
        else if (view.Bottom + room > _reader.ScrollY + _reader.Height) _reader.SmoothScrollTo(0, view.Bottom + room - _reader.Height);
    }

    public bool Move(FocusSearchDirection dir)
    {
        if (_closing || _buttons == null) return true;
        var at = FindFocus();
        var needs = Children(_notes).Where(v => v.Focusable).ToList();
        var buttons = Children(_buttons).ToList();
        bool up = dir == FocusSearchDirection.Up, down = dir == FocusSearchDirection.Down;
        bool left = dir == FocusSearchDirection.Left, right = dir == FocusSearchDirection.Right;

        if (at == null) { FocusStop(buttons.FirstOrDefault()); return true; }

        if (ReferenceEquals(at, _gallery))
        {
            if (left) TurnPicture(-1);
            else if (right && _picture < _pictureAdapter.ItemCount - 1) TurnPicture(1);
            else if (right && _wide || down && !_wide) EnterReader();
            else if (down) FocusStop(buttons.FirstOrDefault());
            return true;
        }

        int button = buttons.IndexOf(at);
        if (button >= 0)
        {
            if (_wide)
            {
                if (up) FocusStop(button > 0 ? buttons[button - 1] : _gallery);
                else if (down && button < buttons.Count - 1) FocusStop(buttons[button + 1]);
                else if (right) EnterReader();
            }
            else if (up) EnterReader();
            else if (left && button > 0) FocusStop(buttons[button - 1]);
            else if (right && button < buttons.Count - 1) FocusStop(buttons[button + 1]);
            return true;
        }

        // In the text. Up and down walk through the required mods, then scroll.
        if (left && _wide) { FocusStop(buttons.FirstOrDefault()); return true; }
        int need = needs.IndexOf(at);
        if (need >= 0)
        {
            if (down && need < needs.Count - 1) FocusStop(needs[need + 1]);
            else if (down) UiKit.FocusAndScrollIntoView(_reader, null);
            else if (up && need > 0) FocusStop(needs[need - 1]);
            else if (up && _reader.ScrollY > 0) _reader.SmoothScrollTo(0, 0);
            else if (up) FocusStop(_gallery);
            return true;
        }
        if (down)
        {
            if (!_wide && !_reader.CanScrollVertically(1)) FocusStop(buttons.FirstOrDefault());
            else _reader.SmoothScrollBy(0, Dp(130));
        }
        else if (up)
        {
            var above = needs.LastOrDefault();
            if (above != null && above.Bottom > _reader.ScrollY) FocusStop(above);
            else if (_reader.ScrollY > 0) _reader.SmoothScrollBy(0, -Dp(130));
            else FocusStop(_gallery);
        }
        return true;

        void EnterReader()
        {
            var first = needs.FirstOrDefault(v => v.Bottom > _reader.ScrollY && v.Top < _reader.ScrollY + _reader.Height);
            if (first != null) FocusStop(first); else UiKit.FocusAndScrollIntoView(_reader, null);
        }
    }

    private static IEnumerable<View> Children(ViewGroup group) => Enumerable.Range(0, group.ChildCount).Select(i => group.GetChildAt(i)!);

    // ==================== The growing panel ====================

    /// <summary>
    /// Draws itself anywhere between a card and its full size. It moves, scales evenly and widens its own
    /// outline, so nothing is stretched and nothing is laid out again while it moves.
    /// </summary>
    private sealed class RevealPanel : FrameLayout
    {
        private readonly RoundedOutline _outline;
        private readonly ImageView _snapshot;
        private float _progress;
        private float _startX, _startY, _startScale = 0.94f, _startHeight;
        private bool _hasCard;

        public LinearLayout Content { get; }

        public RevealPanel(Context ctx, ValleyTheme theme) : base(ctx)
        {
            Clickable = true; // Taps inside must not reach the background, which closes the preview.
            Focusable = false;
            UiKit.DisableSystemFocusWash(this);
            SetBackgroundColor(theme.Parse(theme.Surface));
            _outline = new RoundedOutline { Radius = UiKit.Dp(ctx, UiKit.Corner) };
            OutlineProvider = _outline;
            ClipToOutline = true;
            PivotX = PivotY = 0f;

            Content = new LinearLayout(ctx);
            AddView(Content, new LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));
            _snapshot = new ImageView(ctx) { Visibility = ViewStates.Gone };
            _snapshot.SetScaleType(ImageView.ScaleType.FitXy);
            AddView(_snapshot, new LayoutParams(ViewGroup.LayoutParams.MatchParent, 10));
        }

        public void StartFrom(ModCard? card)
        {
            _hasCard = card is { Width: > 0, Height: > 0 } && Width > 0;
            if (!_hasCard)
            {
                _startScale = 0.94f;
                _startX = Width * 0.03f;
                _startY = Height * 0.03f;
                _startHeight = Height;
                _snapshot.Visibility = ViewStates.Gone;
                return;
            }
            int[] from = new int[2], here = new int[2];
            card!.GetLocationInWindow(from);
            ((View)Parent!).GetLocationInWindow(here);
            _startScale = card.Width / (float)Width;
            _startX = from[0] - here[0] - Left;
            _startY = from[1] - here[1] - Top;
            _startHeight = Math.Min(Height, card.Height / _startScale);

            var picture = Bitmap.CreateBitmap(card.Width, card.Height, Bitmap.Config.Argb8888!);
            using (var canvas = new Canvas(picture)) card.Draw(canvas);
            _snapshot.SetImageBitmap(picture);
            _snapshot.LayoutParameters = new LayoutParams(ViewGroup.LayoutParams.MatchParent, (int)(card.Height / _startScale));
            _snapshot.Visibility = ViewStates.Visible;
        }

        /// <summary>Drops the picture of the card once the panel is fully open.</summary>
        public void Settle()
        {
            Progress = 1f;
            _snapshot.Visibility = ViewStates.Gone;
            _snapshot.SetImageDrawable(null);
        }

        public float Progress
        {
            get => _progress;
            set
            {
                _progress = value;
                float scale = _startScale + (1f - _startScale) * value;
                ScaleX = ScaleY = scale;
                TranslationX = _startX * (1f - value);
                TranslationY = _startY * (1f - value);
                _outline.Height = (int)(_startHeight + (Height - _startHeight) * value);
                _outline.Radius = UiKit.Dp(Context!, 14 + 4 * value) / scale;
                InvalidateOutline();
                // The card's picture leaves early and the panel is solid behind it, so the two never read as a double image.
                _snapshot.Alpha = Math.Clamp(1f - value / 0.35f, 0f, 1f);
                Content.Alpha = _hasCard ? Math.Clamp((value - 0.2f) / 0.4f, 0f, 1f) : 1f;
                if (!_hasCard) Alpha = value;
            }
        }

        private sealed class RoundedOutline : ViewOutlineProvider
        {
            public int Height;
            public float Radius;
            public override void GetOutline(View? view, Outline? outline) => outline?.SetRoundRect(0, 0, view!.Width, Height, Radius);
        }
    }
}
