using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Android.Graphics;
using Android.Views;
using Android.Widget;
using ValleyDuo.Services;
using Orientation = Android.Widget.Orientation;

namespace ValleyDuo.UI;

/// <summary>
/// Redesigned Mods Page:
/// - Multi-column responsive Grid (2 columns portrait, 3 columns landscape handheld)
/// - Staggered rise-up tile animations + focus/press tactile lift
/// - Zero stock Android popups: custom themed Mod Details, Nexus Files & API Key modals
/// </summary>
public static class ModsView
{
    private static bool _showingBrowse;
    private static string _searchQuery = "";
    private static string _filterMode = "all";
    private static string _browseFeed = "curated";
    private static List<NexusModSummary> _cachedFeed = ModManagerService.CuratedPopularMods.ToList();

    public static View Build(MainActivity activity, ValleyTheme theme)
    {
        var scroll = UiKit.ScrollContainer(activity, theme, out var root);
        bool isLandscape = activity.Resources?.Configuration?.Orientation == Android.Content.Res.Orientation.Landscape;
        int columns = isLandscape ? 3 : 2;

        // Top Segmented Switcher
        var segRow = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
        var segLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        segLp.BottomMargin = UiKit.Dp(activity, 12);
        segRow.LayoutParameters = segLp;

        var instBtn = !_showingBrowse
            ? UiKit.PrimaryButton(activity, theme, "Installed", () => { _showingBrowse = false; activity.RefreshCurrentTab(); })
            : UiKit.SecondaryButton(activity, theme, "Installed", () => { _showingBrowse = false; activity.RefreshCurrentTab(); });
        instBtn.LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f);

        var browseBtn = _showingBrowse
            ? UiKit.PrimaryButton(activity, theme, "Browse & Download", () => { _showingBrowse = true; activity.RefreshCurrentTab(); })
            : UiKit.SecondaryButton(activity, theme, "Browse & Download", () => { _showingBrowse = true; activity.RefreshCurrentTab(); });
        var bLp = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f);
        bLp.LeftMargin = UiKit.Dp(activity, 8);
        browseBtn.LayoutParameters = bLp;

        segRow.AddView(instBtn);
        segRow.AddView(browseBtn);
        root.AddView(segRow);

        if (!_showingBrowse)
            BuildInstalledGrid(activity, theme, root, columns);
        else
            BuildBrowseGrid(activity, theme, root, columns);

        return scroll;
    }

    private static void BuildInstalledGrid(MainActivity activity, ValleyTheme theme, LinearLayout root, int columns)
    {
        var allMods = ModManagerService.ScanInstalledMods();

        // Compact Top Action Bar
        var actionRow = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
        var aLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        aLp.BottomMargin = UiKit.Dp(activity, 10);
        actionRow.LayoutParameters = aLp;

        var addBtn = UiKit.PrimaryButton(activity, theme, "+ Install Archive", () => activity.PickLocalModArchive());
        addBtn.LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f);
        actionRow.AddView(addBtn);

        var packBtn = UiKit.SecondaryButton(activity, theme, "Essential Pack", () => activity.RunInstallEssentialPack());
        var pLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent);
        pLp.LeftMargin = UiKit.Dp(activity, 8);
        packBtn.LayoutParameters = pLp;
        actionRow.AddView(packBtn);
        root.AddView(actionRow);

        // Search input
        var search = UiKit.InputBox(activity, theme, "Search installed mods...", _searchQuery);
        var sLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        sLp.BottomMargin = UiKit.Dp(activity, 10);
        search.LayoutParameters = sLp;
        search.EditorAction += (_, _) =>
        {
            _searchQuery = search.Text ?? "";
            activity.RefreshCurrentTab();
        };
        root.AddView(search);

        // Filter Chips
        var chipRow = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
        var cLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        cLp.BottomMargin = UiKit.Dp(activity, 12);
        chipRow.LayoutParameters = cLp;

        int activeCount = allMods.Count(m => m.IsEnabled);
        int disabledCount = allMods.Count(m => !m.IsEnabled);
        int updateCount = allMods.Count(m => !string.IsNullOrEmpty(m.AvailableUpdateVersion));

        foreach (var (id, label) in new[]
        {
            ("all", $"All ({allMods.Count})"),
            ("active", $"Active ({activeCount})"),
            ("disabled", $"Off ({disabledCount})"),
            ("updates", $"Updates ({updateCount})")
        })
        {
            bool sel = _filterMode == id;
            var pill = UiKit.Pill(
                activity,
                label,
                sel ? theme.Parse(theme.Primary) : theme.Parse(theme.SurfaceElevated),
                sel ? theme.Parse(theme.PrimaryText) : theme.Parse(theme.TextSecondary));
            var plp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent);
            plp.RightMargin = UiKit.Dp(activity, 8);
            pill.LayoutParameters = plp;
            pill.Click += (_, _) => { _filterMode = id; _searchQuery = search.Text ?? ""; activity.RefreshCurrentTab(); };
            chipRow.AddView(pill);
        }
        root.AddView(chipRow);

        var filtered = allMods.Where(m =>
        {
            if (_filterMode == "active" && !m.IsEnabled) return false;
            if (_filterMode == "disabled" && m.IsEnabled) return false;
            if (_filterMode == "updates" && string.IsNullOrEmpty(m.AvailableUpdateVersion)) return false;
            if (!string.IsNullOrWhiteSpace(_searchQuery))
            {
                var q = _searchQuery.Trim();
                return m.Name.Contains(q, StringComparison.OrdinalIgnoreCase)
                    || m.Author.Contains(q, StringComparison.OrdinalIgnoreCase)
                    || m.UniqueId.Contains(q, StringComparison.OrdinalIgnoreCase);
            }
            return true;
        }).ToList();

        if (filtered.Count == 0)
        {
            var empty = UiKit.Card(activity, theme, 20);
            empty.AddView(UiKit.TitleText(activity, theme, "No matching mods", 15f));
            empty.AddView(UiKit.BodyText(activity, theme, "Install a local .zip/.7z/.rar archive or switch to Browse & Download.", 13f));
            root.AddView(empty);
            return;
        }

        // Responsive Multi-Column Grid with Staggered Rise-Up Animations
        int tileIdx = 0;
        for (int i = 0; i < filtered.Count; i += columns)
        {
            var row = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
            var rLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
            rLp.BottomMargin = UiKit.Dp(activity, 10);
            row.LayoutParameters = rLp;

            for (int c = 0; c < columns; c++)
            {
                int idx = i + c;
                if (idx < filtered.Count)
                {
                    var mod = filtered[idx];
                    var tile = BuildInstalledModTile(activity, theme, mod);
                    var tLp = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.MatchParent, 1f);
                    if (c < columns - 1) tLp.RightMargin = UiKit.Dp(activity, 10);
                    tile.LayoutParameters = tLp;
                    row.AddView(tile);
                    UiKit.AnimateRiseUp(tile, tileIdx++, stepDelayMs: 28, travelDp: 26f);
                }
                else
                {
                    var spacer = new View(activity);
                    var sLp2 = new LinearLayout.LayoutParams(0, 1, 1f);
                    if (c < columns - 1) sLp2.RightMargin = UiKit.Dp(activity, 10);
                    spacer.LayoutParameters = sLp2;
                    row.AddView(spacer);
                }
            }
            root.AddView(row);
        }
    }

    private static LinearLayout BuildInstalledModTile(MainActivity activity, ValleyTheme theme, InstalledModInfo mod)
    {
        bool isBundled = mod.UniqueId.Equals("Cordless.ValleyDuo", StringComparison.OrdinalIgnoreCase);
        bool hasUpdate = !string.IsNullOrEmpty(mod.AvailableUpdateVersion);
        bool hasMissing = mod.MissingDependencies.Count > 0;

        var tile = new LinearLayout(activity) { Orientation = Orientation.Vertical };
        int p = UiKit.Dp(activity, 13);
        tile.SetPadding(p, p, p, p);
        UiKit.AttachInteractiveLift(tile, theme, radiusDp: 14f, elevatedSurface: isBundled);

        // Top Accent Strip + Status Dot + Quick Toggle
        var topRow = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
        topRow.SetGravity(GravityFlags.CenterVertical);

        var accentDot = new View(activity);
        var dotColor = hasUpdate ? theme.Parse(theme.Primary)
            : hasMissing ? theme.Parse(theme.Warning)
            : mod.IsEnabled ? theme.Parse(theme.Success)
            : theme.Parse(theme.TextMuted);
        accentDot.Background = UiKit.RoundedBox(dotColor, UiKit.Dp(activity, 4));
        var dLp = new LinearLayout.LayoutParams(UiKit.Dp(activity, 8), UiKit.Dp(activity, 8));
        dLp.RightMargin = UiKit.Dp(activity, 6);
        accentDot.LayoutParameters = dLp;
        topRow.AddView(accentDot);

        string badgeText = isBundled ? "BUNDLED" : hasUpdate ? $"UPD {mod.AvailableUpdateVersion}" : hasMissing ? "DEP" : mod.IsEnabled ? "ON" : "OFF";
        var statusLbl = new TextView(activity) { Text = badgeText, TextSize = 9.5f, LetterSpacing = 0.06f };
        statusLbl.SetTypeface(Typeface.DefaultBold, TypefaceStyle.Bold);
        statusLbl.SetTextColor(dotColor);
        statusLbl.LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f);
        topRow.AddView(statusLbl);

        var verTv = UiKit.BodyText(activity, theme, $"v{mod.Version}", 10.5f, muted: true);
        topRow.AddView(verTv);
        tile.AddView(topRow);

        // Mod Title
        var titleTv = UiKit.TitleText(activity, theme, mod.Name, 14f);
        titleTv.SetMaxLines(2);
        titleTv.SetPadding(0, UiKit.Dp(activity, 8), 0, UiKit.Dp(activity, 2));
        tile.AddView(titleTv);

        // Author
        var authTv = UiKit.BodyText(activity, theme, $"by {mod.Author}", 11f, muted: true);
        authTv.SetMaxLines(1);
        tile.AddView(authTv);

        // Short Description
        if (!string.IsNullOrWhiteSpace(mod.Description))
        {
            var descTv = UiKit.BodyText(activity, theme, mod.Description, 11.5f);
            descTv.SetMaxLines(2);
            descTv.SetPadding(0, UiKit.Dp(activity, 6), 0, UiKit.Dp(activity, 8));
            descTv.LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, 0, 1f);
            tile.AddView(descTv);
        }

        // Clean Footer: Quick Toggle Pill
        var footer = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
        footer.SetGravity(GravityFlags.CenterVertical);
        var fLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        fLp.TopMargin = UiKit.Dp(activity, 6);
        footer.LayoutParameters = fLp;

        var togglePill = UiKit.Pill(
            activity,
            mod.IsEnabled ? "Enabled" : "Disabled",
            mod.IsEnabled ? theme.Parse(theme.SurfaceElevated) : Color.Argb(80, 120, 120, 120),
            mod.IsEnabled ? theme.Parse(theme.Success) : theme.Parse(theme.TextMuted));
        togglePill.Click += (_, _) =>
        {
            ModManagerService.ToggleModEnabled(mod);
            activity.ShowToast($"{mod.Name} {(mod.IsEnabled ? "enabled" : "disabled")}");
            activity.RefreshCurrentTab();
        };
        footer.AddView(togglePill);
        tile.AddView(footer);

        // Tap anywhere on the tile to open the custom themed Mod Details modal!
        tile.Click += (_, _) => OpenInstalledModModal(activity, theme, mod);
        return tile;
    }

    private static void OpenInstalledModModal(MainActivity activity, ValleyTheme theme, InstalledModInfo mod)
    {
        bool isBundled = mod.UniqueId.Equals("Cordless.ValleyDuo", StringComparison.OrdinalIgnoreCase);
        var actions = new List<ModalAction>();

        actions.Add(new ModalAction(
            mod.IsEnabled ? "Disable Mod" : "Enable Mod",
            () =>
            {
                ModManagerService.ToggleModEnabled(mod);
                activity.ShowToast($"{mod.Name} {(mod.IsEnabled ? "enabled" : "disabled")}");
                activity.RefreshCurrentTab();
            },
            Primary: true));

        if (mod.NexusModId.HasValue)
        {
            actions.Add(new ModalAction(
                !string.IsNullOrEmpty(mod.AvailableUpdateVersion) ? "Update on Nexus" : "Nexus Files",
                () => OpenNexusModSheet(activity, theme, new NexusModSummary
                {
                    ModId = mod.NexusModId.Value,
                    Name = mod.Name,
                    Author = mod.Author,
                    Version = mod.Version,
                    Summary = mod.Description
                })));
        }

        if (!isBundled)
        {
            actions.Add(new ModalAction("Remove", () =>
            {
                UiKit.ShowConfirmModal(
                    activity,
                    $"Remove {mod.Name}?",
                    $"Delete folder '{mod.FolderName}' from Mods/?",
                    "Remove",
                    () =>
                    {
                        ModManagerService.DeleteMod(mod);
                        activity.ShowToast($"Removed {mod.Name}");
                        activity.RefreshCurrentTab();
                    },
                    danger: true);
            }, Danger: true));
        }

        UiKit.ShowModal(
            activity,
            mod.Name,
            $"v{mod.Version}  •  by {mod.Author}  •  {mod.UniqueId}",
            (body, _) =>
            {
                if (!string.IsNullOrWhiteSpace(mod.Description))
                {
                    var d = UiKit.BodyText(activity, theme, mod.Description, 13.5f);
                    d.SetLineSpacing(0f, 1.25f);
                    body.AddView(d);
                }
                if (mod.MissingDependencies.Count > 0)
                {
                    var w = UiKit.BodyText(activity, theme, "\nMissing required dependencies:\n• " + string.Join("\n• ", mod.MissingDependencies), 12.5f);
                    w.SetTextColor(theme.Parse(theme.Warning));
                    body.AddView(w);
                }
                if (!string.IsNullOrEmpty(mod.AvailableUpdateVersion))
                {
                    var u = UiKit.BodyText(activity, theme, $"\nUpdate available: v{mod.AvailableUpdateVersion} (detected from SMAPI log)", 12.5f);
                    u.SetTextColor(theme.Parse(theme.Primary));
                    body.AddView(u);
                }
                var pathTv = UiKit.BodyText(activity, theme, $"\nFolder: {mod.FolderName}", 11.5f, muted: true);
                body.AddView(pathTv);
            },
            actions.ToArray());
    }

    private static void BuildBrowseGrid(MainActivity activity, ValleyTheme theme, LinearLayout root, int columns)
    {
        var apiKey = ConfigManager.Current.NexusApiKey;

        // Nexus API Key Banner
        var keyCard = UiKit.Card(activity, theme, 14, elevated: true);
        var keyRow = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
        keyRow.SetGravity(GravityFlags.CenterVertical);
        var kCol = new LinearLayout(activity) { Orientation = Orientation.Vertical };
        kCol.LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f);
        kCol.AddView(UiKit.TitleText(activity, theme, string.IsNullOrWhiteSpace(apiKey) ? "Connect Nexus Mods API Key" : "Nexus Mods Connected", 14f));
        kCol.AddView(UiKit.BodyText(activity, theme,
            string.IsNullOrWhiteSpace(apiKey)
                ? "Add your free Personal API Key for live Nexus feeds & in-app file lookup."
                : "Live Nexus feeds & mod file lookup active.", 11.5f));
        var kBtn = UiKit.SecondaryButton(activity, theme, string.IsNullOrWhiteSpace(apiKey) ? "Set Key" : "Manage",
            () => PromptNexusApiKey(activity, theme));
        keyRow.AddView(kCol);
        keyRow.AddView(kBtn);
        keyCard.AddView(keyRow);
        root.AddView(keyCard);

        // Search Bar
        var searchRow = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
        var srLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        srLp.BottomMargin = UiKit.Dp(activity, 10);
        searchRow.LayoutParameters = srLp;

        var searchInput = UiKit.InputBox(activity, theme, "Search catalog or paste Nexus Mod ID / URL...");
        searchInput.LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f);
        var goBtn = UiKit.PrimaryButton(activity, theme, "Find", async () =>
        {
            var q = (searchInput.Text ?? "").Trim();
            if (string.IsNullOrEmpty(q)) return;

            var idMatch = Regex.Match(q, @"(?:mods/)?(\d+)");
            if (idMatch.Success && int.TryParse(idMatch.Groups[1].Value, out int modId))
            {
                if (!string.IsNullOrWhiteSpace(ConfigManager.Current.NexusApiKey))
                {
                    activity.ShowToast($"Looking up Nexus Mod #{modId}...");
                    var found = await ModManagerService.FetchNexusModByIdAsync(modId, ConfigManager.Current.NexusApiKey);
                    if (found != null)
                    {
                        OpenNexusModSheet(activity, theme, found);
                        return;
                    }
                }
                OpenNexusModSheet(activity, theme, new NexusModSummary { ModId = modId, Name = $"Nexus Mod #{modId}" });
                return;
            }

            _cachedFeed = ModManagerService.CuratedPopularMods
                .Where(m => m.Name.Contains(q, StringComparison.OrdinalIgnoreCase)
                         || m.Summary.Contains(q, StringComparison.OrdinalIgnoreCase)
                         || m.Author.Contains(q, StringComparison.OrdinalIgnoreCase))
                .ToList();
            if (_cachedFeed.Count == 0)
                activity.OpenExternalUrl($"https://www.nexusmods.com/stardewvalley/search/?BH=0&gsearch={Uri.EscapeDataString(q)}&gsearchtype=mods");
            else
                activity.RefreshCurrentTab();
        });
        var gLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent);
        gLp.LeftMargin = UiKit.Dp(activity, 8);
        goBtn.LayoutParameters = gLp;
        searchRow.AddView(searchInput);
        searchRow.AddView(goBtn);
        root.AddView(searchRow);

        // Feed Selector Chips
        var feedRow = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
        var fLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        fLp.BottomMargin = UiKit.Dp(activity, 12);
        feedRow.LayoutParameters = fLp;

        foreach (var (id, label) in new[]
        {
            ("curated", "Essentials"),
            ("trending", "Trending"),
            ("latest_updated", "Updated"),
            ("latest_added", "New")
        })
        {
            bool sel = _browseFeed == id;
            var pill = UiKit.Pill(
                activity,
                label,
                sel ? theme.Parse(theme.Primary) : theme.Parse(theme.SurfaceElevated),
                sel ? theme.Parse(theme.PrimaryText) : theme.Parse(theme.TextSecondary));
            var plp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent);
            plp.RightMargin = UiKit.Dp(activity, 8);
            pill.LayoutParameters = plp;
            pill.Click += async (_, _) =>
            {
                _browseFeed = id;
                if (id == "curated")
                {
                    _cachedFeed = ModManagerService.CuratedPopularMods.ToList();
                    activity.RefreshCurrentTab();
                }
                else
                {
                    if (string.IsNullOrWhiteSpace(ConfigManager.Current.NexusApiKey))
                    {
                        PromptNexusApiKey(activity, theme);
                        return;
                    }
                    try
                    {
                        activity.ShowToast($"Loading {label} from Nexus Mods...");
                        _cachedFeed = await ModManagerService.FetchNexusFeedAsync(id, ConfigManager.Current.NexusApiKey);
                        activity.RefreshCurrentTab();
                    }
                    catch (Exception ex) { activity.ShowToast($"Nexus fetch failed: {ex.Message}"); }
                }
            };
            feedRow.AddView(pill);
        }
        root.AddView(feedRow);

        // Multi-Column Animated Grid for Nexus Browse
        var installedNexusIds = new HashSet<int>(ModManagerService.ScanInstalledMods().Where(m => m.NexusModId.HasValue).Select(m => m.NexusModId!.Value));
        int tileIdx = 0;
        for (int i = 0; i < _cachedFeed.Count; i += columns)
        {
            var row = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
            var rLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
            rLp.BottomMargin = UiKit.Dp(activity, 10);
            row.LayoutParameters = rLp;

            for (int c = 0; c < columns; c++)
            {
                int idx = i + c;
                if (idx < _cachedFeed.Count)
                {
                    var item = _cachedFeed[idx];
                    bool installed = installedNexusIds.Contains(item.ModId);
                    var tile = BuildBrowseModTile(activity, theme, item, installed);
                    var tLp = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.MatchParent, 1f);
                    if (c < columns - 1) tLp.RightMargin = UiKit.Dp(activity, 10);
                    tile.LayoutParameters = tLp;
                    row.AddView(tile);
                    UiKit.AnimateRiseUp(tile, tileIdx++, stepDelayMs: 28, travelDp: 26f);
                }
                else
                {
                    var spacer = new View(activity);
                    var sLp2 = new LinearLayout.LayoutParams(0, 1, 1f);
                    if (c < columns - 1) sLp2.RightMargin = UiKit.Dp(activity, 10);
                    spacer.LayoutParameters = sLp2;
                    row.AddView(spacer);
                }
            }
            root.AddView(row);
        }
    }

    private static LinearLayout BuildBrowseModTile(MainActivity activity, ValleyTheme theme, NexusModSummary item, bool installed)
    {
        var tile = new LinearLayout(activity) { Orientation = Orientation.Vertical };
        int p = UiKit.Dp(activity, 13);
        tile.SetPadding(p, p, p, p);
        UiKit.AttachInteractiveLift(tile, theme, radiusDp: 14f);

        var topRow = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
        topRow.SetGravity(GravityFlags.CenterVertical);
        var catLbl = new TextView(activity)
        {
            Text = string.IsNullOrWhiteSpace(item.Category) ? $"NEXUS #{item.ModId}" : item.Category.ToUpperInvariant(),
            TextSize = 9.5f,
            LetterSpacing = 0.06f
        };
        catLbl.SetTypeface(Typeface.DefaultBold, TypefaceStyle.Bold);
        catLbl.SetTextColor(installed ? theme.Parse(theme.Success) : theme.Parse(theme.Primary));
        catLbl.LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f);
        topRow.AddView(catLbl);

        if (installed)
            topRow.AddView(UiKit.Pill(activity, "✓", theme.Parse(theme.Success), theme.Parse(theme.PrimaryText)));
        tile.AddView(topRow);

        var titleTv = UiKit.TitleText(activity, theme, item.Name, 14f);
        titleTv.SetMaxLines(2);
        titleTv.SetPadding(0, UiKit.Dp(activity, 6), 0, UiKit.Dp(activity, 2));
        tile.AddView(titleTv);

        tile.AddView(UiKit.BodyText(activity, theme, $"by {item.Author}", 11f, muted: true));

        if (!string.IsNullOrWhiteSpace(item.Summary))
        {
            var sum = UiKit.BodyText(activity, theme, item.Summary, 11.5f);
            sum.SetMaxLines(3);
            sum.SetPadding(0, UiKit.Dp(activity, 6), 0, UiKit.Dp(activity, 6));
            tile.AddView(sum);
        }

        tile.Click += (_, _) => OpenNexusModSheet(activity, theme, item);
        return tile;
    }

    private static void PromptNexusApiKey(MainActivity activity, ValleyTheme theme)
    {
        EditText? et = null;
        UiKit.ShowModal(
            activity,
            "Nexus Mods API Key",
            "Connect your free Personal API Key from Nexus Mods",
            (body, _) =>
            {
                body.AddView(UiKit.BodyText(activity, theme, "Find your Personal API Key at nexusmods.com/users/myaccount?tab=api+access", 12.5f));
                et = UiKit.InputBox(activity, theme, "Paste Nexus Mods API key...", ConfigManager.Current.NexusApiKey);
                var eLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
                eLp.TopMargin = UiKit.Dp(activity, 10);
                et.LayoutParameters = eLp;
                body.AddView(et);
            },
            new[]
            {
                new ModalAction("Get Key", () => activity.OpenExternalUrl("https://www.nexusmods.com/users/myaccount?tab=api+access")),
                new ModalAction("Save & Verify", async () =>
                {
                    var key = (et?.Text ?? "").Trim();
                    ConfigManager.Current.NexusApiKey = key;
                    ConfigManager.Save();
                    if (!string.IsNullOrEmpty(key))
                    {
                        var (valid, user, premium) = await ModManagerService.ValidateNexusApiKeyAsync(key);
                        activity.ShowToast(valid
                            ? $"Signed in as {user} ({(premium ? "Premium — direct download enabled" : "Free account")})"
                            : "Key saved, but validation failed.");
                    }
                    activity.RefreshCurrentTab();
                }, Primary: true)
            });
    }

    private static async void OpenNexusModSheet(MainActivity activity, ValleyTheme theme, NexusModSummary mod)
    {
        var apiKey = ConfigManager.Current.NexusApiKey;
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            UiKit.ShowModal(
                activity,
                mod.Name,
                $"by {mod.Author}  •  Nexus #{mod.ModId}",
                (body, _) =>
                {
                    body.AddView(UiKit.BodyText(activity, theme,
                        $"{mod.Summary}\n\nOpen this mod on Nexus Mods to download its archive, then tap '+ Install Archive' (or add your free Nexus API key for in-app file browsing).", 13f));
                },
                new[]
                {
                    new ModalAction("Set API Key", () => PromptNexusApiKey(activity, theme)),
                    new ModalAction("Open on Nexus", () => activity.OpenExternalUrl(mod.NexusUrl), Primary: true)
                });
            return;
        }

        try
        {
            activity.ShowToast($"Loading files for {mod.Name}...");
            var files = await ModManagerService.FetchNexusModFilesAsync(mod.ModId, apiKey);
            if (files.Count == 0)
            {
                activity.OpenExternalUrl(mod.NexusUrl);
                return;
            }

            var opts = files.Select(f => new ActionMenuOption(
                $"{f.Name}  (v{f.Version})",
                $"{f.SizeKb / 1024.0:F1} MB  •  {f.CategoryName}  •  {f.FileName}",
                async () =>
                {
                    try
                    {
                        var link = await ModManagerService.GetNexusDownloadLinkAsync(mod.ModId, f.FileId, apiKey);
                        if (string.IsNullOrWhiteSpace(link))
                        {
                            activity.ShowToast("Free Nexus accounts download via browser — once saved, tap '+ Install Archive'.");
                            activity.OpenExternalUrl($"{mod.NexusUrl}?tab=files&file_id={f.FileId}");
                            return;
                        }
                        var prog = new Progress<string>(msg => activity.ShowToast(msg));
                        var installed = await ModManagerService.DownloadAndInstallFromUrlAsync(link, f.FileName, prog);
                        activity.ShowToast($"Installed: {string.Join(", ", installed)}");
                        activity.RefreshCurrentTab();
                    }
                    catch (Exception ex) { activity.ShowToast($"Download failed: {ex.Message}"); }
                },
                Highlight: f.IsPrimary)).ToList();

            opts.Add(new ActionMenuOption("Open Nexus Web Page", mod.NexusUrl, () => activity.OpenExternalUrl(mod.NexusUrl)));
            UiKit.ShowActionMenu(activity, $"Download {mod.Name}", "Select a release file to download & install", opts);
        }
        catch (Exception ex)
        {
            activity.ShowToast($"Could not fetch files: {ex.Message}");
            activity.OpenExternalUrl(mod.NexusUrl);
        }
    }
}
