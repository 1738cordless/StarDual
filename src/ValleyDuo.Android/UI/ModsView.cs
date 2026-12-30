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
public sealed class ModsView : FrameLayout, ICursorPage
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
    private readonly LinearLayout _column;
    private readonly LinearLayout _topRow;
    private readonly HorizontalScrollView _chipScroll;
    private readonly LinearLayout _chipRow;
    private readonly RecyclerView _grid;
    private readonly RoomyGridLayoutManager _layout;
    private readonly CardAdapter _adapter;
    private readonly TextView _message;
    private readonly Button _retry;
    private readonly Android.OS.Handler _ui = new(Android.OS.Looper.MainLooper!);

    private List<InstalledModInfo> _installed = new();
    private bool _scanned;
    private bool _loadingPage;
    private bool _pageFailed;
    private int _feedRequest;
    private long _retryAt;
    private int _typing;
    private int _lastFocused;
    private bool _onCards;
    private string? _lastKey;
    private ModPreview? _preview;

    public ValleyTheme Theme => _theme;
    internal MainActivity Activity => _activity;
    internal IReadOnlyList<InstalledModInfo> Installed => _installed;
    internal int CoverWidth => Math.Max(240, _grid.Width / Math.Max(1, _layout.SpanCount));

    public ModsView(MainActivity activity, ValleyTheme theme) : base(activity)
    {
        _activity = activity;
        _theme = theme;
        int Dp(float v) => UiKit.Dp(activity, v);

        var column = _column = new LinearLayout(activity) { Orientation = Orientation.Vertical };
        AddView(column, new LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));

        _topRow = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
        _topRow.SetGravity(GravityFlags.CenterVertical);
        _topRow.SetPadding(Dp(28), Dp(22), Dp(28), Dp(8));
        _topRow.SetClipToPadding(false);
        _topRow.SetClipChildren(false);
        column.SetClipChildren(false);
        column.AddView(_topRow);

        _chipScroll = new HorizontalScrollView(activity) { HorizontalScrollBarEnabled = false, Focusable = false };
        _chipScroll.SetClipToPadding(false);
        _chipScroll.SetPadding(Dp(12), 0, Dp(28), Dp(4));
        _chipRow = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
        _chipScroll.AddView(_chipRow);
        column.AddView(_chipScroll);

        var list = new FrameLayout(activity);
        column.AddView(list, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, 0, 1f));

        _grid = new CardGrid(activity) { VerticalScrollBarEnabled = false, Focusable = false, HasFixedSize = true };
        UiKit.DisableSystemFocusWash(_grid);
        _grid.SetClipToPadding(false);
        _grid.SetPadding(Dp(20), Dp(10), Dp(20), Dp(36));
        // Cards fade out below the filters instead of being cut off by nothing.
        _grid.VerticalFadingEdgeEnabled = true;
        _grid.SetFadingEdgeLength(Dp(24));
        // The default animator cross-fades old and new cards over each other, which looks like ghosting.
        _grid.SetItemAnimator(null);
        // Android keeps five spare cards, fewer than one screen, and would build the rest again on every change of list.
        _grid.GetRecycledViewPool().SetMaxRecycledViews(0, 24);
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
        list.AddView(_message, new LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));
        _retry = UiKit.SecondaryButton(activity, theme, "Try again", LoadNextPage, icon: UiIconKind.Refresh, focusKey: "mods:retry");
        _retry.Visibility = ViewStates.Gone;
        list.AddView(_retry, new LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent, GravityFlags.Center) { TopMargin = Dp(28) });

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
            if (first && FindFocus() == null) FocusCard(0);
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
            if (current == null || !ReferenceEquals(current, _retry)) { RestoreCursor(null); return true; }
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
            case FocusSearchDirection.Down when _retry.Visibility == ViewStates.Visible: _onCards = true; UiKit.FocusAndScrollIntoView(_retry, null); break;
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
        _onCards = false;
        _lastKey = UiKit.GetFocusKey(view);
        UiKit.FocusAndScrollIntoView(view, null);
        if (ReferenceEquals(view.Parent, _chipRow))
        {
            int x = view.Left - (_chipScroll.Width - view.Width) / 2;
            if (UiMotion.Enabled) _chipScroll.SmoothScrollTo(x, 0); else _chipScroll.ScrollTo(x, 0);
        }
    }

    /// <summary>Called when the view with the cursor went away, for example a placeholder whose mod has loaded.</summary>
    public bool RestoreCursor(string? key)
    {
        if (_preview != null)
        {
            _preview.RestoreCursor(key);
            return true;
        }
        if (_onCards && _adapter.ItemCount > 0)
        {
            // After scrolling by touch, carry on from what is on the screen.
            int from = _layout.FindFirstCompletelyVisibleItemPosition(), to = _layout.FindLastVisibleItemPosition();
            FocusCard(from >= 0 && (_lastFocused < from || _lastFocused > to) ? from : _lastFocused);
        }
        else if (_onCards && _retry.Visibility == ViewStates.Visible) UiKit.FocusAndScrollIntoView(_retry, null);
        else if ((UiKit.FindViewByFocusKey(_column, _lastKey) ?? UiKit.FindViewByFocusKey(_topRow, OpenTabKey)) is { } view) FocusInHeader(view);
        return true;
    }

    private static string OpenTabKey => _browsing ? "mods:tab_browse" : "mods:tab_installed";

    internal void FocusCard(int position)
    {
        if (_adapter.ItemCount == 0) { if (UiKit.FindViewByFocusKey(_topRow, OpenTabKey) is { } tab) FocusInHeader(tab); return; }
        position = Math.Clamp(position, 0, _adapter.ItemCount - 1);
        _lastFocused = position;
        _onCards = true;
        if (_grid.FindViewHolderForAdapterPosition(position)?.ItemView is { } view) { FocusView(view); return; }
        _layout.ScrollToPositionWithOffset(position, _grid.PaddingTop);
        _grid.Post(() => { if (position == _lastFocused && _onCards && _grid.FindViewHolderForAdapterPosition(position)?.ItemView is { } v) FocusView(v); });

        void FocusView(View card)
        {
            UiKit.FocusAndScrollIntoView(card, null);
            // Aim for the final spot from wherever the list is now, so holding a direction glides instead of stepping.
            int room = UiKit.Dp(_activity, 26);
            int over = card.Bottom + room - (_grid.Height - (position + _layout.SpanCount >= _adapter.ItemCount ? _grid.PaddingBottom - room : 0));
            int dy = card.Top - room < 0 ? card.Top - room : over > 0 ? over : 0;
            if (dy == 0) return;
            if (UiMotion.Enabled) _grid.SmoothScrollBy(0, dy, new DecelerateInterpolator(1.6f), 260); else _grid.ScrollBy(0, dy);
        }
    }

    // ==================== Header ====================

    private void BuildHeader()
    {
        int Dp(float v) => UiKit.Dp(_activity, v);
        _topRow.RemoveAllViews();

        void Add(View v, int left = 8, bool stretch = false)
        {
            var lp = new LinearLayout.LayoutParams(stretch ? 0 : ViewGroup.LayoutParams.WrapContent, Dp(40), stretch ? 1f : 0f) { LeftMargin = Dp(left) };
            _topRow.AddView(v, lp);
        }

        var back = UiKit.IconChipButton(_activity, _theme, UiIconKind.Back, null, _activity.NavigateBackToHome, focusKey: "nav:back");
        back.ContentDescription = "Back to home";
        Add(back, 0);
        Add(UiKit.Tab(_activity, _theme, "Installed", !_browsing, () => SwitchTo(false), "mods:tab_installed", 20f), 6);
        Add(UiKit.Tab(_activity, _theme, "Browse", _browsing, () => SwitchTo(true), "mods:tab_browse", 20f), 0);

        var search = UiKit.InputBox(_activity, _theme, _browsing ? "Search all mods" : "Search your mods", _browsing ? _query.Search : _installedSearch);
        search.SetSingleLine(true);
        search.ImeOptions = Android.Views.InputMethods.ImeAction.Search;
        search.SetPadding(Dp(16), 0, Dp(16), 0);
        UiKit.SetFocusKey(search, "mods:search");
        search.AfterTextChanged += (_, _) =>
        {
            int now = ++_typing;
            _ui.PostDelayed(() => { if (now == _typing && Handle != IntPtr.Zero) Search(search.Text ?? ""); }, _browsing ? 450 : 120);
        };
        Add(search, 12, stretch: true);

        if (_browsing)
        {
            Add(UiKit.IconChipButton(_activity, _theme, UiIconKind.Sort, SortName(_query.Sort), PickSort, focusKey: "mods:sort"));
            if (string.IsNullOrWhiteSpace(ApiKeyStore.Nexus))
                Add(UiKit.IconChipButton(_activity, _theme, UiIconKind.Account, "Connect Nexus", PromptNexusKey, focusKey: "mods:nexus_key"));
        }
        else
        {
            Add(UiKit.IconChipButton(_activity, _theme, UiIconKind.Plus, "Add mods", PickAddMods, focusKey: "mods:add"));
        }
        BuildChips();
    }

    private void BuildChips()
    {
        var focusedKey = FindFocus() is { } f && ReferenceEquals(f.Parent, _chipRow) ? UiKit.GetFocusKey(f) : null;
        _chipRow.RemoveAllViews();

        void Add(string text, bool selected, Action onClick, string key)
        {
            _chipRow.AddView(UiKit.Tab(_activity, _theme, text, selected, onClick, key, 14f), new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, UiKit.Dp(_activity, 40)));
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
        if (focusedKey != null && UiKit.FindViewByFocusKey(_chipRow, focusedKey) is { } again) FocusInHeader(again);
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
        if (UiKit.FindViewByFocusKey(_topRow, OpenTabKey) is { } tab) FocusInHeader(tab);
        UiMotion.SwapContent(_grid, forward: browse);
        _activity.RefreshLauncherSecondScreen();
    }

    private void PickSort()
    {
        var options = Enum.GetValues<CatalogSort>()
            .Select(s => new ActionMenuOption(SortName(s), SortDetail(s), () => { ChangeQuery(_query with { Sort = s }); BuildHeader(); }, Current: s == _query.Sort))
            .ToList();
        options.Add(new ActionMenuOption(
            _query.IncludeOlder ? "Hide older mods" : "Show older mods too",
            _query.IncludeOlder
                ? "Go back to mods updated since Stardew Valley 1.6"
                : "Adds mods last updated before Stardew Valley 1.6. Many of them no longer work",
            () => ChangeQuery(_query with { IncludeOlder = !_query.IncludeOlder })));
        if (!string.IsNullOrWhiteSpace(ApiKeyStore.Nexus))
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
            new("Essential Pack", "Install or repair the controls and touch fixes", _activity.RunInstallEssentialPack, Icon: UiIconKind.Star)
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
                box = UiKit.InputBox(_activity, _theme, "Personal API Key", ApiKeyStore.Nexus, password: true);
                body.AddView(box, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent) { TopMargin = UiKit.Dp(_activity, 10) });
            },
            new[]
            {
                new ModalAction("Open account page", () => _activity.OpenExternalUrl(keyPage), DismissOnClick: false),
                new ModalAction("Save", async () =>
                {
                    var key = (box?.Text ?? "").Trim();
                    if (!ApiKeyStore.Save(nexus: key)) _activity.ShowToast("The key works now, but couldn't be saved for next time.");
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
        UiMotion.SwapContent(_grid, forward: true, vertical: true);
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

    internal NexusModSummary? InfoFor(int modId) => NexusInfo.GetValueOrDefault(modId);

    internal async Task FetchInfoAsync(List<int> modIds)
    {
        try
        {
            foreach (var mod in await NexusCatalog.FetchByIdsAsync(modIds)) NexusInfo[mod.ModId] = mod;
        }
        catch (Exception ex) { Android.Util.Log.Info("ValleyDuo.Mods", $"No covers for needed mods: {ex.Message}"); }
    }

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
        if (keepPlace && _adapter.PositionAfter(entries, _lastFocused) is { } moved) _lastFocused = moved;
        _adapter.Replace(entries, keepPlace);
        if (!keepPlace)
        {
            _lastFocused = 0;
            _layout.ScrollToPositionWithOffset(0, 0);
        }
        UpdateMessage();
    }

    private void UpdateMessage()
    {
        var text = _adapter.ItemCount > 0 ? ""
            : _browsing ? (_pageFailed ? "Couldn't reach Nexus Mods. Check your internet connection." : "No mods match. Try another word or type.")
            : !_scanned ? ""
            : _installed.Count == 0 ? "No mods yet. Choose Browse to find some."
            : _filter == "problems" ? "Nothing needs attention."
            : "No installed mods match.";
        _message.Text = text;
        _message.Visibility = text.Length > 0 ? ViewStates.Visible : ViewStates.Gone;
        _retry.Visibility = _browsing && _pageFailed && text.Length > 0 ? ViewStates.Visible : ViewStates.Gone;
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
            if (Feed.Count == added || _adapter.HasPlaceholders) ShowEntries(keepPlace: true);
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
        if (card != null)
        {
            _lastFocused = Math.Max(0, _grid.GetChildAdapterPosition(card));
            _onCards = true;
        }
        else if (FindFocus() is { } from && ReferenceEquals(from.Parent, _topRow))
        {
            // Opened by typing its number, so the cursor goes back to the search box.
            _onCards = false;
            _lastKey = UiKit.GetFocusKey(from);
        }
        _preview = new ModPreview(this, _theme, entry, card);
        AddView(_preview, new LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));
    }

    /// <summary>The card a preview should shrink back into, if it is still on screen.</summary>
    internal ModCard? FindCard(string key)
        => Enumerable.Range(0, _grid.ChildCount).Select(i => _grid.GetChildAt(i)).OfType<ModCard>().FirstOrDefault(c => c.Entry?.Key == key);

    /// <summary>The list doesn't need drawing while a mod covers all of it.</summary>
    internal void SetCovered(bool covered) => _column.Visibility = covered ? ViewStates.Invisible : ViewStates.Visible;

    internal void PreviewClosed(ModPreview preview)
    {
        if (_preview == preview) _preview = null;
        SetCovered(false);
        RestoreCursor(null);
        RemoveView(preview);
    }

    protected override void OnSizeChanged(int w, int h, int oldw, int oldh)
    {
        base.OnSizeChanged(w, h, oldw, oldh);
        int columns = Math.Clamp((int)(w / (_activity.Resources?.DisplayMetrics?.Density ?? 2.5f) / 215), 2, 5);
        if (columns != _layout.SpanCount) _grid.Post(() => { _layout.SpanCount = columns; _adapter.NotifyDataSetChanged(); });
    }

    // ==================== Grid plumbing ====================

    /// <summary>Fades cards out at its very edges. Android would do it inside the padding, where cards still show.</summary>
    private sealed class CardGrid : RecyclerView
    {
        public CardGrid(Context ctx) : base(ctx) { }
        protected override bool IsPaddingOffsetRequired => true;
        protected override int TopPaddingOffset => -PaddingTop;
        protected override int BottomPaddingOffset => PaddingBottom;
        protected override int LeftPaddingOffset => -PaddingLeft;
        protected override int RightPaddingOffset => PaddingRight;
    }

    /// <summary>Keeps half a screen of cards ready above and below, so focus always has somewhere to go.</summary>
    private sealed class RoomyGridLayoutManager : GridLayoutManager
    {
        public RoomyGridLayoutManager(Context ctx, int span) : base(ctx, span) { }

        protected override void CalculateExtraLayoutSpace(RecyclerView.State state, int[] extraLayoutSpace)
        {
            extraLayoutSpace[0] = Height / 2;
            extraLayoutSpace[1] = Height / 2;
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
        public bool HasPlaceholders => _entries.Contains(null);

        public override long GetItemId(int position)
        {
            if (_entries[position] is not { } entry) return -1000 - position;
            long id = 1469598103934665603;
            foreach (var ch in entry.Key) id = unchecked((id ^ ch) * 1099511628211);
            return id & long.MaxValue;
        }

        /// <summary>Where the mod at a position ends up in a new list. Null for a placeholder or a mod that isn't in it.</summary>
        public int? PositionAfter(List<ModEntry?> entries, int position)
        {
            if (position >= _entries.Count || _entries[position]?.Key is not { } key) return null;
            int at = entries.FindIndex(e => e?.Key == key);
            return at < 0 ? null : at;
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
            int gap = UiKit.Dp(parent.Context!, 8);
            card.LayoutParameters = new RecyclerView.LayoutParams(ViewGroup.LayoutParams.MatchParent, CardHeight(parent.Context!)) { LeftMargin = gap, RightMargin = gap, TopMargin = gap, BottomMargin = gap / 2 };
            card.Opened = c => _page.Open(c.Entry!, c);
            return new CardHolder(card);
        }

        private int CardHeight(Context ctx)
            => ModCard.HeightFor(ctx, (_page._grid.Width - _page._grid.PaddingLeft - _page._grid.PaddingRight) / _page._layout.SpanCount - 2 * UiKit.Dp(ctx, 8));

        public override void OnBindViewHolder(RecyclerView.ViewHolder holder, int position)
        {
            var card = (ModCard)holder.ItemView;
            int height = CardHeight(card.Context!);
            if (card.LayoutParameters is { } size && size.Height != height)
            {
                size.Height = height;
                card.LayoutParameters = size;
            }
            card.Toggled = _browsing ? null : c => _page.Toggle(c.Entry!.Installed!);
            card.Bind(_entries[position], _page.CoverWidth);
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
