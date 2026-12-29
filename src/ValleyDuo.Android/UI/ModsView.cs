using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Android.Content;
using Android.Graphics;
using Android.Views;
using Android.Views.Animations;
using Android.Widget;
using AndroidX.RecyclerView.Widget;
using ValleyDuo.Services;
using ValleyDuo.Services.Mods;
using Orientation = Android.Widget.Orientation;

namespace ValleyDuo.UI;

/// <summary>
/// The mods page: installed mods, and every Stardew Valley mod on Nexus that should run here.
/// The page stays alive while it is open. Cards are recycled, disk and network work runs in the
/// background, and only what changed is redrawn.
/// </summary>
public sealed class ModsView : FrameLayout
{
    // Kept between visits so the page opens where it was left.
    private static bool _browsing;
    private static string _installedSearch = "";
    private static string _filter = "all";
    private static CatalogQuery _query = new();
    private static readonly List<NexusModSummary> Feed = new();
    private static readonly Dictionary<int, NexusModSummary> NexusInfo = new();
    private static readonly HashSet<int> NotOnNexus = new();
    private static int _feedOffset;
    private static bool _feedEnded;

    private readonly MainActivity _activity;
    private readonly ValleyTheme _theme;
    private readonly LinearLayout _topRow;
    private readonly HorizontalScrollView _chipScroll;
    private readonly LinearLayout _chipRow;
    private readonly RecyclerView _grid;
    private readonly RoomyGridLayoutManager _layout;
    private readonly CardAdapter _adapter;
    private readonly TextView _message;
    private readonly Android.OS.Handler _ui = new(Android.OS.Looper.MainLooper!);

    private List<InstalledModInfo> _installed = new();
    private bool _scanned;
    private bool _moved;
    private bool _loadingPage;
    private bool _pageFailed;
    private int _feedRequest;
    private long _retryAt;
    private int _typing;
    private int _lastFocused;
    private ModPreview? _preview;

    public ValleyTheme Theme => _theme;
    internal MainActivity Activity => _activity;

    public ModsView(MainActivity activity, ValleyTheme theme) : base(activity)
    {
        _activity = activity;
        _theme = theme;
        int Dp(float v) => UiKit.Dp(activity, v);
        SetBackgroundColor(theme.Parse(theme.Background));

        var column = new LinearLayout(activity) { Orientation = Orientation.Vertical };
        AddView(column, new LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));

        _topRow = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
        _topRow.SetGravity(GravityFlags.CenterVertical);
        _topRow.SetPadding(Dp(20), Dp(12), Dp(20), Dp(8));
        column.AddView(_topRow);

        _chipScroll = new HorizontalScrollView(activity) { HorizontalScrollBarEnabled = false, Focusable = false, HorizontalFadingEdgeEnabled = true };
        _chipScroll.SetFadingEdgeLength(Dp(24));
        _chipScroll.SetClipToPadding(false);
        _chipScroll.SetPadding(Dp(20), 0, Dp(20), Dp(10));
        _chipRow = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
        _chipScroll.AddView(_chipRow);
        column.AddView(_chipScroll);

        var list = new FrameLayout(activity);
        column.AddView(list, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, 0, 1f));

        _grid = new RecyclerView(activity) { VerticalScrollBarEnabled = false, Focusable = false, HasFixedSize = true };
        UiKit.DisableSystemFocusWash(_grid);
        _grid.SetClipToPadding(false);
        _grid.SetPadding(Dp(14), Dp(4), Dp(14), Dp(28));
        // The default animator cross-fades old and new cards over each other, which looks like ghosting.
        _grid.SetItemAnimator(null);
        _layout = new RoomyGridLayoutManager(activity, 3);
        _grid.SetLayoutManager(_layout);
        _adapter = new CardAdapter(this);
        _grid.SetAdapter(_adapter);
        _grid.AddOnScrollListener(new NearEndListener(this));
        list.AddView(_grid, new LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));

        _message = UiKit.BodyText(activity, theme, "", 13.5f, muted: true);
        _message.Gravity = GravityFlags.Center;
        _message.SetPadding(Dp(40), 0, Dp(40), Dp(40));
        _message.Visibility = ViewStates.Gone;
        _message.Click += (_, _) => { if (_pageFailed) LoadNextPage(); };
        UiKit.DisableSystemFocusWash(_message);
        list.AddView(_message, new LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));

        BuildHeader();
        ShowEntries(keepPlace: false);
        Reload();
    }

    // ==================== Called by MainActivity ====================

    /// <summary>Reads the installed mods again and updates the page in place.</summary>
    public async void Reload()
    {
        try
        {
            _installed = await Task.Run(ModManagerService.ScanInstalledMods);
            bool first = !_scanned;
            _scanned = true;
            if (Handle == IntPtr.Zero) return;
            BuildChips();
            ShowEntries(keepPlace: true);
            _preview?.InstalledModsChanged();
            if (first && !_moved && _adapter.ItemCount > 0) FocusCard(0);
            await FillInNexusInfoAsync();
        }
        catch (Exception ex) { Android.Util.Log.Warn("ValleyDuo.Mods", $"Couldn't list mods: {ex}"); }
    }

    public void DownloadChanged() => _preview?.DownloadChanged();

    /// <returns>Whether the page used the press, by closing the preview.</returns>
    public bool HandleBack()
    {
        if (_preview == null) return false;
        _preview.Back();
        return true;
    }

    /// <summary>L1 and R1 switch lists, or turn the pictures while a preview is open.</summary>
    public void HandleShoulder(bool right)
    {
        if (_preview != null) _preview.TurnPicture(right ? 1 : -1);
        else SwitchTo(!_browsing);
    }

    public bool Move(FocusSearchDirection dir)
    {
        _moved = true;
        if (_preview != null) return _preview.Move(dir);

        var current = FindFocus();
        var card = current == null ? null : _grid.FindContainingItemView(current);
        if (card != null)
        {
            int pos = _grid.GetChildAdapterPosition(card), span = _layout.SpanCount, count = _adapter.ItemCount;
            if (pos < 0) return true;
            switch (dir)
            {
                case FocusSearchDirection.Left when pos % span > 0: FocusCard(pos - 1); break;
                case FocusSearchDirection.Right when pos % span < span - 1 && pos + 1 < count: FocusCard(pos + 1); break;
                case FocusSearchDirection.Up when pos >= span: FocusCard(pos - span); break;
                case FocusSearchDirection.Up: FocusNearest(_chipRow, card); break;
                case FocusSearchDirection.Down when pos + span < count: FocusCard(pos + span); break;
                case FocusSearchDirection.Down when pos / span < (count - 1) / span: FocusCard(count - 1); break;
            }
            return true;
        }

        var row = current?.Parent is LinearLayout parent && (ReferenceEquals(parent, _topRow) || ReferenceEquals(parent, _chipRow)) ? parent : null;
        if (row == null)
        {
            if (current == null || !ReferenceEquals(current, _message)) { FocusCard(_lastFocused); return true; }
            if (dir == FocusSearchDirection.Up) FocusNearest(_chipRow, current);
            return true;
        }
        switch (dir)
        {
            case FocusSearchDirection.Left or FocusSearchDirection.Right:
                var stops = Stops(row);
                int next = stops.IndexOf(current!) + (dir == FocusSearchDirection.Right ? 1 : -1);
                if (next >= 0 && next < stops.Count) FocusInHeader(stops[next]);
                break;
            case FocusSearchDirection.Down when row == _topRow: FocusNearest(_chipRow, current!); break;
            case FocusSearchDirection.Down when _adapter.ItemCount > 0: FocusCard(_lastFocused); break;
            case FocusSearchDirection.Down when _message.Visibility == ViewStates.Visible && _pageFailed: UiKit.FocusAndScrollIntoView(_message, null); break;
            case FocusSearchDirection.Up when row == _chipRow: FocusNearest(_topRow, current!); break;
        }
        return true;
    }

    // ==================== Focus ====================

    private static List<View> Stops(ViewGroup row)
        => Enumerable.Range(0, row.ChildCount).Select(i => row.GetChildAt(i)!).Where(v => v.Focusable && v.Visibility == ViewStates.Visible).ToList();

    private void FocusNearest(ViewGroup row, View from)
    {
        static int Centre(View v) { var at = new int[2]; v.GetLocationInWindow(at); return at[0] + v.Width / 2; }
        int x = Centre(from);
        var best = Stops(row).MinBy(v => Math.Abs(Centre(v) - x));
        if (best != null) FocusInHeader(best);
    }

    private void FocusInHeader(View view)
    {
        UiKit.FocusAndScrollIntoView(view, null);
        if (ReferenceEquals(view.Parent, _chipRow))
            _chipScroll.SmoothScrollTo(view.Left - (_chipScroll.Width - view.Width) / 2, 0);
    }

    internal void FocusCard(int position)
    {
        if (_adapter.ItemCount == 0) { if (Stops(_topRow) is { Count: > 0 } top) FocusInHeader(top[Math.Min(1, top.Count - 1)]); return; }
        position = Math.Clamp(position, 0, _adapter.ItemCount - 1);
        _lastFocused = position;
        if (_grid.FindViewHolderForAdapterPosition(position)?.ItemView is { } view) { FocusView(view); return; }
        _layout.ScrollToPositionWithOffset(position, _grid.PaddingTop);
        _grid.Post(() => { if (_grid.FindViewHolderForAdapterPosition(position)?.ItemView is { } v) FocusView(v); });

        void FocusView(View card)
        {
            UiKit.FocusAndScrollIntoView(card, null);
            // Aim for the final spot from wherever the list is now, so holding a direction glides instead of stepping.
            int room = UiKit.Dp(_activity, 26);
            int over = card.Bottom + room - (_grid.Height - (position + _layout.SpanCount >= _adapter.ItemCount ? _grid.PaddingBottom - room : 0));
            int dy = card.Top - room < 0 ? card.Top - room : over > 0 ? over : 0;
            if (dy != 0) _grid.SmoothScrollBy(0, dy, new DecelerateInterpolator(1.4f), 190);
        }
    }

    // ==================== Header ====================

    private void BuildHeader()
    {
        int Dp(float v) => UiKit.Dp(_activity, v);
        _topRow.RemoveAllViews();

        void Add(View v, int left = 8, bool stretch = false)
        {
            var lp = new LinearLayout.LayoutParams(stretch ? 0 : ViewGroup.LayoutParams.WrapContent, Dp(38), stretch ? 1f : 0f) { LeftMargin = Dp(left) };
            _topRow.AddView(v, lp);
        }

        Add(UiKit.IconChipButton(_activity, _theme, UiIconKind.Back, "Home", _activity.NavigateBackToHome, focusKey: "nav:back"), 0);
        Add(Chip("Installed", !_browsing, () => SwitchTo(false), "mods:tab_installed"), 14);
        Add(Chip("Browse", _browsing, () => SwitchTo(true), "mods:tab_browse"));

        var search = UiKit.InputBox(_activity, _theme, _browsing ? "Search all mods, or paste a Nexus link" : "Search installed mods", _browsing ? _query.Search : _installedSearch);
        search.SetSingleLine(true);
        search.ImeOptions = Android.Views.InputMethods.ImeAction.Search;
        search.SetPadding(Dp(14), 0, Dp(14), 0);
        UiKit.SetFocusKey(search, "mods:search");
        search.AfterTextChanged += (_, _) =>
        {
            int now = ++_typing;
            _ui.PostDelayed(() => { if (now == _typing && Handle != IntPtr.Zero) Search(search.Text ?? ""); }, _browsing ? 450 : 120);
        };
        Add(search, 14, stretch: true);

        if (_browsing)
        {
            Add(Chip(SortName(_query.Sort), false, PickSort, "mods:sort", ModIconKind.Sort));
            if (string.IsNullOrWhiteSpace(ConfigManager.Current.NexusApiKey))
                Add(Chip("Connect Nexus", false, PromptNexusKey, "mods:nexus_key", ModIconKind.Account));
        }
        else
        {
            Add(Chip("Add mods", false, PickAddMods, "mods:add", ModIconKind.Download));
        }
        BuildChips();
    }

    private void BuildChips()
    {
        var focusedKey = FindFocus() is { } f && ReferenceEquals(f.Parent, _chipRow) ? UiKit.GetFocusKey(f) : null;
        _chipRow.RemoveAllViews();

        void Add(string text, bool selected, Action onClick, string key)
        {
            var lp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, UiKit.Dp(_activity, 32)) { RightMargin = UiKit.Dp(_activity, 8) };
            _chipRow.AddView(Chip(text, selected, onClick, key), lp);
        }

        if (_browsing)
        {
            Add("All types", _query.Category.Length == 0, () => ChangeQuery(_query with { Category = "" }), "mods:cat:");
            foreach (var category in NexusCatalog.Categories)
                Add(category, _query.Category == category, () => ChangeQuery(_query with { Category = category }), "mods:cat:" + category);
        }
        else
        {
            foreach (var (id, label, count) in new[]
            {
                ("all", "All", _installed.Count),
                ("on", "On", _installed.Count(m => m.IsEnabled)),
                ("off", "Off", _installed.Count(m => !m.IsEnabled)),
                ("updates", "Updates", _installed.Count(HasUpdate)),
                ("problems", "Needs attention", _installed.Count(NeedsAttention))
            })
            {
                if (count == 0 && id is "updates" or "problems" && _filter != id) continue;
                Add($"{label}  {count}", _filter == id, () => { _filter = id; BuildChips(); ShowEntries(keepPlace: false); }, "mods:filter:" + id);
            }
        }
        if (focusedKey != null && UiKit.FindViewByFocusKey(_chipRow, focusedKey) is { } again) UiKit.FocusAndScrollIntoView(again, null);
    }

    private TextView Chip(string text, bool selected, Action onClick, string key, ModIconKind? icon = null)
    {
        int Dp(float v) => UiKit.Dp(_activity, v);
        var primary = _theme.Parse(_theme.Primary);
        var fill = selected ? primary : _theme.Parse(_theme.SurfaceElevated);
        var ink = _theme.Parse(selected ? _theme.PrimaryText : _theme.TextPrimary);
        var chip = new TextView(_activity) { Text = text, TextSize = 12.5f, Gravity = GravityFlags.Center, Focusable = true, Clickable = true };
        chip.SetSingleLine(true);
        chip.SetTypeface(Typeface.DefaultBold, TypefaceStyle.Bold);
        chip.SetTextColor(ink);
        chip.SetPadding(Dp(14), 0, Dp(14), 0);
        chip.Background = UiKit.FocusableStateBox(
            fill, selected ? fill : UiKit.BlendColors(fill, primary, 0.1f),
            selected ? Color.Transparent : _theme.Parse(_theme.Border),
            selected ? (_theme.IsDark ? Color.White : Color.Black) : primary,
            Dp(19), Math.Max(1, Dp(0.85f)), Dp(2.2f), Color.Transparent);
        if (icon != null)
        {
            chip.SetCompoundDrawables(new ModIcon(_activity, icon.Value, ink, 13), null, null, null);
            chip.CompoundDrawablePadding = Dp(7);
        }
        UiKit.DisableSystemFocusWash(chip);
        UiKit.SetFocusKey(chip, key);
        chip.Click += (_, _) => onClick();
        return chip;
    }

    private void SwitchTo(bool browse)
    {
        if (_browsing == browse) return;
        _browsing = browse;
        _typing++;
        BuildHeader();
        _lastFocused = 0;
        ShowEntries(keepPlace: false);
        _chipScroll.ScrollTo(0, 0);
        if (UiKit.FindViewByFocusKey(_topRow, browse ? "mods:tab_browse" : "mods:tab_installed") is { } tab) UiKit.FocusAndScrollIntoView(tab, null);
        FadeInGrid();
        _activity.RefreshLauncherSecondScreen();
    }

    /// <summary>The new list fades in over the plain background. The old one is already gone, so the two never overlap.</summary>
    private void FadeInGrid()
    {
        _grid.Animate()?.Cancel();
        _grid.Alpha = 0f;
        _grid.TranslationY = UiKit.Dp(_activity, 10);
        _grid.Animate()?.Alpha(1f).TranslationY(0f).SetDuration(200).SetInterpolator(new DecelerateInterpolator(1.8f)).WithLayer().Start();
    }

    private void PickSort()
    {
        var options = Enum.GetValues<CatalogSort>()
            .Select(s => new ActionMenuOption(SortName(s), SortDetail(s), () => { ChangeQuery(_query with { Sort = s }); BuildHeader(); }, Highlight: s == _query.Sort))
            .ToList();
        options.Add(new ActionMenuOption(
            _query.IncludeOlder ? "Hide older mods" : "Show older mods too",
            _query.IncludeOlder
                ? "Go back to mods updated since Stardew Valley 1.6"
                : "Adds mods last updated before Stardew Valley 1.6. Many of them no longer work",
            () => ChangeQuery(_query with { IncludeOlder = !_query.IncludeOlder })));
        if (!string.IsNullOrWhiteSpace(ConfigManager.Current.NexusApiKey))
            options.Add(new ActionMenuOption("Nexus account", "Change or remove your Nexus key", PromptNexusKey));
        UiKit.ShowActionMenu(_activity, "Sort and show", "Choose how mods are ordered", options);
    }

    private static string SortName(CatalogSort sort) => sort switch
    {
        CatalogSort.Endorsements => "Most liked",
        CatalogSort.Updated => "Recently updated",
        CatalogSort.Newest => "Newest",
        CatalogSort.Name => "Name",
        _ => "Most downloaded"
    };

    private static string SortDetail(CatalogSort sort) => sort switch
    {
        CatalogSort.Endorsements => "By endorsements on Nexus Mods",
        CatalogSort.Updated => "Mods with fresh updates first",
        CatalogSort.Newest => "Mods that were just added",
        CatalogSort.Name => "From A to Z",
        _ => "The mods most players use"
    };

    private void PickAddMods()
    {
        var options = new List<ActionMenuOption>
        {
            new("Install from a file", "Pick .zip, .7z or .rar files you downloaded", _activity.PickLocalModArchive, Highlight: true, Icon: UiIconKind.Folder),
            new("Browse mods", "Find mods on Nexus Mods", () => SwitchTo(true), Icon: UiIconKind.Search),
            new("Essential Pack", "Install or repair the controls and touch fixes", _activity.RunInstallEssentialPack, Icon: UiIconKind.Sparkle)
        };
        if (AppPaths.HasCinderboxMods)
            options.Add(new("Import from Cinderbox", "Copy the mods you already use there", _activity.PromptImportCinderboxModsOnly, Icon: UiIconKind.Folder));
        UiKit.ShowActionMenu(_activity, "Add mods", "Where are they coming from?", options);
    }

    internal void PromptNexusKey()
    {
        const string keyPage = "https://www.nexusmods.com/users/myaccount?tab=api+access";
        EditText? box = null;
        UiKit.ShowModal(_activity, "Connect Nexus Mods", "Browsing needs no account. Downloading does, and a free one is enough.",
            (body, _) =>
            {
                body.AddView(UiKit.BodyText(_activity, _theme, "Open your Nexus account page, copy the Personal API Key at the bottom, and paste it here.", 12.5f));
                box = UiKit.InputBox(_activity, _theme, "Personal API Key", ConfigManager.Current.NexusApiKey);
                body.AddView(box, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent) { TopMargin = UiKit.Dp(_activity, 10) });
            },
            new[]
            {
                new ModalAction("Open account page", () => _activity.OpenExternalUrl(keyPage), DismissOnClick: false),
                new ModalAction("Save", async () =>
                {
                    var key = (box?.Text ?? "").Trim();
                    ConfigManager.Current.NexusApiKey = key;
                    ConfigManager.Save();
                    BuildHeader();
                    if (key.Length == 0) return;
                    var (valid, user, premium) = await ModManagerService.ValidateNexusApiKeyAsync(key);
                    _activity.ShowToast(!valid ? "Nexus didn't accept that key. Check that you copied all of it."
                        : premium ? $"Connected as {user}. Mods will download with one tap."
                        : $"Connected as {user}. Nexus asks free accounts to confirm each download on its website.");
                }, Primary: true)
            });
    }

    // ==================== Lists ====================

    private static bool HasUpdate(InstalledModInfo m) => !string.IsNullOrEmpty(m.AvailableUpdateVersion);
    private static bool NeedsAttention(InstalledModInfo m) => m.IsEnabled && (m.Problems.Count > 0 || m.MissingDependencies.Count > 0);

    private void Search(string text)
    {
        if (!_browsing)
        {
            if (_installedSearch == text) return;
            _installedSearch = text;
            ShowEntries(keepPlace: false);
            return;
        }
        var link = Regex.Match(text, @"nexusmods\.com/stardewvalley/mods/(\d+)|^\s*#?(\d{2,6})\s*$");
        if (link.Success)
        {
            OpenNexusMod(int.Parse(link.Groups[1].Success ? link.Groups[1].Value : link.Groups[2].Value));
            return;
        }
        if (text.Trim() != _query.Search) ChangeQuery(_query with { Search = text.Trim() });
    }

    internal async void OpenNexusMod(int modId)
    {
        try
        {
            if (!NexusInfo.TryGetValue(modId, out var mod))
            {
                mod = (await NexusCatalog.FetchByIdsAsync(new[] { modId })).FirstOrDefault();
                if (mod == null) { _activity.ShowToast("Nexus has no Stardew Valley mod with that number."); return; }
                NexusInfo[modId] = mod;
            }
            if (Handle != IntPtr.Zero) Open(EntryFor(mod), null);
        }
        catch (Exception ex) { _activity.ShowToast($"Couldn't open that mod: {ex.Message}"); }
    }

    private void ChangeQuery(CatalogQuery query)
    {
        if (query == _query && !_pageFailed) return;
        _query = query;
        Feed.Clear();
        _feedOffset = 0;
        _feedEnded = false;
        _feedRequest++;
        _loadingPage = false;
        _pageFailed = false;
        _lastFocused = 0;
        BuildChips();
        ShowEntries(keepPlace: false);
        FadeInGrid();
    }

    internal ModEntry EntryFor(NexusModSummary mod)
        => new() { Nexus = mod, Installed = _installed.FirstOrDefault(m => m.NexusModId == mod.ModId) };

    internal ModEntry EntryFor(InstalledModInfo mod)
        => new() { Installed = mod, Nexus = mod.NexusModId is { } id ? NexusInfo.GetValueOrDefault(id) : null };

    internal InstalledModInfo? FindInstalled(ModEntry entry)
        => _installed.FirstOrDefault(m => entry.Installed != null
            ? m.UniqueId.Equals(entry.Installed.UniqueId, StringComparison.OrdinalIgnoreCase) && EntryFor(m).Key == entry.Key
            : m.NexusModId == entry.Nexus?.ModId)
        ?? _installed.FirstOrDefault(m => entry.Installed != null && m.UniqueId.Equals(entry.Installed.UniqueId, StringComparison.OrdinalIgnoreCase));

    internal InstalledModInfo? FindInstalled(int nexusModId) => _installed.FirstOrDefault(m => m.NexusModId == nexusModId);

    private void ShowEntries(bool keepPlace)
    {
        List<ModEntry?> entries;
        if (_browsing)
        {
            entries = Feed.Select(m => (ModEntry?)EntryFor(m)).ToList();
            if (entries.Count == 0 && !_pageFailed && !_feedEnded) entries.AddRange(new ModEntry?[_layout.SpanCount * 3]);
            if (Feed.Count == 0 && !_feedEnded && !_pageFailed) LoadNextPage();
        }
        else
        {
            var words = _installedSearch.Trim();
            entries = _installed.Where(m => _filter switch
                {
                    "on" => m.IsEnabled,
                    "off" => !m.IsEnabled,
                    "updates" => HasUpdate(m),
                    "problems" => NeedsAttention(m),
                    _ => true
                })
                .Where(m => words.Length == 0 || new[] { m.Name, m.Author, m.UniqueId }.Any(t => t.Contains(words, StringComparison.OrdinalIgnoreCase)))
                .Select(m => (ModEntry?)EntryFor(m)).ToList();
        }
        _adapter.Replace(entries, keepPlace);
        if (!keepPlace) _layout.ScrollToPositionWithOffset(0, 0);
        UpdateMessage();
    }

    private void UpdateMessage()
    {
        var text = _adapter.ItemCount > 0 ? ""
            : _browsing ? (_pageFailed ? "Couldn't reach Nexus Mods. Check your internet connection, then tap here to try again." : "No mods match. Try another word or type.")
            : !_scanned ? ""
            : _installed.Count == 0 ? "No mods yet. Choose Browse to find some."
            : _filter == "problems" ? "Nothing needs attention."
            : "No installed mods match.";
        _message.Text = text;
        _message.Visibility = text.Length > 0 ? ViewStates.Visible : ViewStates.Gone;
        _message.Focusable = _message.Clickable = _browsing && _pageFailed;
    }

    private async void LoadNextPage()
    {
        if (_loadingPage || _feedEnded || !_browsing || System.Environment.TickCount64 < _retryAt && Feed.Count > 0) return;
        _loadingPage = true;
        if (_pageFailed && Feed.Count == 0) { _pageFailed = false; ShowPlaceholders(); }
        _pageFailed = false;
        int request = ++_feedRequest;
        try
        {
            int added = 0;
            // A page can be all known-broken mods, so keep going until there is something new to show.
            while (added == 0 && !_feedEnded)
            {
                var query = _query;
                int offset = _feedOffset;
                var page = await NexusCatalog.FetchPageAsync(query, offset);
                if (request != _feedRequest || Handle == IntPtr.Zero) return;

                _feedOffset = offset + page.Received;
                _feedEnded = page.Received == 0 || _feedOffset >= page.Total;
                var known = ModManagerService.KnownStatuses;
                var seen = Feed.Select(m => m.ModId).ToHashSet();
                foreach (var mod in page.Mods)
                {
                    NexusInfo[mod.ModId] = mod;
                    if (!query.IncludeOlder && NexusCatalog.FindKnownProblem(mod, known) != null) continue;
                    if (!seen.Add(mod.ModId)) continue;
                    Feed.Add(mod);
                    added++;
                }
            }
            if (!_browsing) return;
            if (Feed.Count == added) ShowEntries(keepPlace: true);
            else _adapter.Append(Feed.Skip(Feed.Count - added).Select(m => (ModEntry?)EntryFor(m)));
            UpdateMessage();
            _grid.Post(LoadMoreIfNearEnd);
        }
        catch (Exception ex)
        {
            if (request != _feedRequest || Handle == IntPtr.Zero) return;
            Android.Util.Log.Warn("ValleyDuo.Mods", $"Nexus list failed: {ex.Message}");
            _pageFailed = true;
            if (Feed.Count == 0) ShowEntries(keepPlace: false);
            else
            {
                _retryAt = System.Environment.TickCount64 + 5000;
                _activity.ShowToast("Couldn't load more mods. Scroll again in a moment to retry.");
            }
        }
        finally { if (request == _feedRequest) _loadingPage = false; }
    }

    private void LoadMoreIfNearEnd()
    {
        if (Handle != IntPtr.Zero && _browsing && Feed.Count > 0 && _layout.FindLastVisibleItemPosition() >= _adapter.ItemCount - _layout.SpanCount * 5)
            LoadNextPage();
    }

    private void ShowPlaceholders()
    {
        _adapter.Replace(new List<ModEntry?>(new ModEntry?[_layout.SpanCount * 3]), keepPlace: false);
        UpdateMessage();
    }

    /// <summary>Gives installed mods their Nexus cover and download count.</summary>
    private async Task FillInNexusInfoAsync()
    {
        var missing = _installed.Select(m => m.NexusModId).OfType<int>().Where(id => id > 0 && !NexusInfo.ContainsKey(id) && !NotOnNexus.Contains(id)).Distinct().ToList();
        if (missing.Count == 0) return;
        try
        {
            foreach (var mod in await NexusCatalog.FetchByIdsAsync(missing)) NexusInfo[mod.ModId] = mod;
            NotOnNexus.UnionWith(missing.Where(id => !NexusInfo.ContainsKey(id)));
            if (Handle != IntPtr.Zero && !_browsing) ShowEntries(keepPlace: true);
        }
        catch (Exception ex) { Android.Util.Log.Info("ValleyDuo.Mods", $"No covers for installed mods: {ex.Message}"); }
    }

    internal void Toggle(InstalledModInfo mod)
    {
        try { ModManagerService.ToggleModEnabled(mod); }
        catch (Exception ex) { _activity.ShowToast($"Couldn't change {mod.Name}: {ex.Message}"); }
        Reload();
        _activity.RefreshLauncherSecondScreen();
    }

    // ==================== Preview ====================

    internal void Open(ModEntry entry, ModCard? card)
    {
        if (_preview != null) { _preview.Show(entry); return; }
        _grid.StopScroll();
        if (card != null) _lastFocused = Math.Max(0, _grid.GetChildAdapterPosition(card));
        _preview = new ModPreview(this, _theme, entry, card);
        AddView(_preview, new LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));
    }

    /// <summary>The card a preview should shrink back into, if it is still on screen.</summary>
    internal ModCard? FindCard(string key)
        => Enumerable.Range(0, _grid.ChildCount).Select(i => _grid.GetChildAt(i)).OfType<ModCard>().FirstOrDefault(c => c.Entry?.Key == key);

    internal void PreviewClosed(ModPreview preview)
    {
        RemoveView(preview);
        if (_preview == preview) _preview = null;
        FocusCard(_lastFocused);
    }

    protected override void OnSizeChanged(int w, int h, int oldw, int oldh)
    {
        base.OnSizeChanged(w, h, oldw, oldh);
        int columns = Math.Clamp((int)(w / (_activity.Resources?.DisplayMetrics?.Density ?? 2.5f) / 215), 2, 5);
        if (columns != _layout.SpanCount) _grid.Post(() => { _layout.SpanCount = columns; _adapter.NotifyDataSetChanged(); });
    }

    // ==================== Grid plumbing ====================

    /// <summary>Keeps a screen of cards ready above and below, so focus always has somewhere to go.</summary>
    private sealed class RoomyGridLayoutManager : GridLayoutManager
    {
        public RoomyGridLayoutManager(Context ctx, int span) : base(ctx, span) { }

        protected override void CalculateExtraLayoutSpace(RecyclerView.State state, int[] extraLayoutSpace)
        {
            extraLayoutSpace[0] = Height / 2;
            extraLayoutSpace[1] = Height;
        }

        // FocusCard does the scrolling. Without these two the list would also jump by itself and the moves would fight.
        public override bool RequestChildRectangleOnScreen(RecyclerView parent, View child, Rect rect, bool immediate, bool focusedChildVisible) => false;
        public override bool OnRequestChildFocus(RecyclerView parent, RecyclerView.State state, View child, View? focused) => true;
    }

    private sealed class CardHolder : RecyclerView.ViewHolder
    {
        public CardHolder(ModCard card) : base(card) { }
    }

    private sealed class CardAdapter : RecyclerView.Adapter
    {
        private readonly ModsView _page;
        private List<ModEntry?> _entries = new();

        public CardAdapter(ModsView page)
        {
            _page = page;
            HasStableIds = true;
        }

        public override int ItemCount => _entries.Count;

        public override long GetItemId(int position)
        {
            if (_entries[position] is not { } entry) return -1000 - position;
            long id = 1469598103934665603;
            foreach (var ch in entry.Key) id = unchecked((id ^ ch) * 1099511628211);
            return id & long.MaxValue;
        }

        public void Replace(List<ModEntry?> entries, bool keepPlace)
        {
            // The same mods in the same order only need their contents refreshed.
            bool sameOrder = keepPlace && entries.Count == _entries.Count && !entries.Where((e, i) => e?.Key != _entries[i]?.Key).Any();
            _entries = entries;
            if (sameOrder) NotifyItemRangeChanged(0, entries.Count, "contents");
            else NotifyDataSetChanged();
        }

        public void Append(IEnumerable<ModEntry?> more)
        {
            int start = _entries.Count;
            _entries.AddRange(more);
            NotifyItemRangeInserted(start, _entries.Count - start);
        }

        public override RecyclerView.ViewHolder OnCreateViewHolder(ViewGroup parent, int viewType)
        {
            var card = new ModCard(parent.Context!, _page._theme);
            int gap = UiKit.Dp(parent.Context!, 6);
            card.LayoutParameters = new RecyclerView.LayoutParams(ViewGroup.LayoutParams.MatchParent, UiKit.Dp(parent.Context!, ModCard.HeightDp)) { LeftMargin = gap, RightMargin = gap, TopMargin = gap, BottomMargin = gap };
            card.Opened = c => _page.Open(c.Entry!, c);
            return new CardHolder(card);
        }

        public override void OnBindViewHolder(RecyclerView.ViewHolder holder, int position)
        {
            var card = (ModCard)holder.ItemView;
            card.Toggled = _browsing ? null : c => _page.Toggle(c.Entry!.Installed!);
            card.Bind(_entries[position], Math.Max(240, _page._grid.Width / Math.Max(1, _page._layout.SpanCount)));
        }
    }

    private sealed class NearEndListener : RecyclerView.OnScrollListener
    {
        private readonly ModsView _page;
        public NearEndListener(ModsView page) => _page = page;

        public override void OnScrolled(RecyclerView recyclerView, int dx, int dy)
        {
            if (dy > 0) _page.LoadMoreIfNearEnd();
        }
    }
}
