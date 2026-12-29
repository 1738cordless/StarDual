using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Android.App;
using Android.Content;
using Android.Graphics;
using Android.Views;
using Android.Widget;
using ValleyDuo.Services;

namespace ValleyDuo.UI;

/// <summary>
/// Full Mod Manager + Nexus Mods Browser & Downloader screen.
/// </summary>
public static class ModsView
{
    private static bool _showingBrowse;
    private static string _searchQuery = "";
    private static string _filterMode = "all"; // all, active, disabled, updates
    private static string _browseFeed = "curated"; // curated, trending, latest_updated, latest_added
    private static List<NexusModSummary> _cachedFeed = ModManagerService.CuratedPopularMods.ToList();

    public static View Build(MainActivity activity, ValleyTheme theme)
    {
        var scroll = UiKit.ScrollContainer(activity, theme, out var root);

        // Top Segmented Switcher: Installed | Browse & Download
        var segRow = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
        var segLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        segLp.BottomMargin = UiKit.Dp(activity, 12);
        segRow.LayoutParameters = segLp;

        var instBtn = !_showingBrowse
            ? UiKit.PrimaryButton(activity, theme, "Installed Mods", () => { _showingBrowse = false; activity.RefreshCurrentTab(); })
            : UiKit.SecondaryButton(activity, theme, "Installed Mods", () => { _showingBrowse = false; activity.RefreshCurrentTab(); });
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
            BuildInstalledSection(activity, theme, root);
        else
            BuildBrowseSection(activity, theme, root);

        return scroll;
    }

    private static void BuildInstalledSection(MainActivity activity, ValleyTheme theme, LinearLayout root)
    {
        var allMods = ModManagerService.ScanInstalledMods();

        // Action Bar: Install Archive (.zip/.7z/.rar) + Essential Pack
        var actionRow = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
        var aLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        aLp.BottomMargin = UiKit.Dp(activity, 10);
        actionRow.LayoutParameters = aLp;

        var addBtn = UiKit.PrimaryButton(activity, theme, "+ Install Archive (.zip / .7z)", () => activity.PickLocalModArchive());
        addBtn.LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f);
        actionRow.AddView(addBtn);

        var packBtn = UiKit.SecondaryButton(activity, theme, "Essential Pack", () => activity.RunInstallEssentialPack());
        var pLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent);
        pLp.LeftMargin = UiKit.Dp(activity, 8);
        packBtn.LayoutParameters = pLp;
        actionRow.AddView(packBtn);
        root.AddView(actionRow);

        // Search box
        var search = UiKit.InputBox(activity, theme, "Filter installed mods by name, author, or ID...", _searchQuery);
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
            empty.AddView(UiKit.BodyText(activity, theme, "Install a local .zip/.7z/.rar archive or switch to Browse & Download to get mods from Nexus.", 13f));
            root.AddView(empty);
            return;
        }

        foreach (var mod in filtered)
        {
            var card = UiKit.Card(activity, theme, 14);
            var topRow = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
            topRow.SetGravity(GravityFlags.CenterVertical);

            var infoCol = new LinearLayout(activity) { Orientation = Orientation.Vertical };
            infoCol.LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f);

            var titleLine = mod.Name + (mod.UniqueId.Equals("Cordless.ValleyDuo", StringComparison.OrdinalIgnoreCase) ? "  [Bundled]" : "");
            infoCol.AddView(UiKit.TitleText(activity, theme, titleLine, 15f));
            infoCol.AddView(UiKit.BodyText(activity, theme, $"v{mod.Version}  •  by {mod.Author}  •  {mod.UniqueId}", 11.5f, muted: true));

            if (!string.IsNullOrWhiteSpace(mod.Description))
            {
                var d = UiKit.BodyText(activity, theme, mod.Description, 12.5f);
                d.SetMaxLines(2);
                d.SetPadding(0, UiKit.Dp(activity, 4), UiKit.Dp(activity, 8), 0);
                infoCol.AddView(d);
            }

            if (mod.MissingDependencies.Count > 0)
            {
                var warn = UiKit.BodyText(activity, theme, "Missing required: " + string.Join(", ", mod.MissingDependencies), 11.5f);
                warn.SetTextColor(theme.Parse(theme.Warning));
                warn.SetPadding(0, UiKit.Dp(activity, 4), 0, 0);
                infoCol.AddView(warn);
            }

            if (!string.IsNullOrEmpty(mod.AvailableUpdateVersion))
            {
                var upd = UiKit.BodyText(activity, theme, $"Update available: v{mod.AvailableUpdateVersion} (detected from SMAPI log)", 12f);
                upd.SetTextColor(theme.Parse(theme.Primary));
                upd.SetPadding(0, UiKit.Dp(activity, 4), 0, 0);
                infoCol.AddView(upd);
            }

            var sw = new Switch(activity) { Checked = mod.IsEnabled, Focusable = true };
            sw.CheckedChange += (_, e) =>
            {
                if (e.IsChecked != mod.IsEnabled)
                {
                    ModManagerService.ToggleModEnabled(mod);
                    activity.ShowToast($"{mod.Name} {(mod.IsEnabled ? "enabled" : "disabled")}");
                }
            };

            topRow.AddView(infoCol);
            topRow.AddView(sw);
            card.AddView(topRow);

            // Secondary row: Nexus / Update / Delete
            var btnRow = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
            var brLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
            brLp.TopMargin = UiKit.Dp(activity, 8);
            btnRow.LayoutParameters = brLp;

            if (mod.NexusModId.HasValue)
            {
                var nxBtn = UiKit.SecondaryButton(activity, theme,
                    !string.IsNullOrEmpty(mod.AvailableUpdateVersion) ? "Update from Nexus" : "Nexus Page",
                    () => OpenNexusModSheet(activity, theme, new NexusModSummary { ModId = mod.NexusModId.Value, Name = mod.Name, Author = mod.Author, Version = mod.Version, Summary = mod.Description }));
                btnRow.AddView(nxBtn);
            }
            else if (!string.IsNullOrEmpty(mod.UpdateUrl))
            {
                var uBtn = UiKit.SecondaryButton(activity, theme, "Open Update", () => activity.OpenExternalUrl(mod.UpdateUrl));
                btnRow.AddView(uBtn);
            }

            if (!mod.UniqueId.Equals("Cordless.ValleyDuo", StringComparison.OrdinalIgnoreCase))
            {
                var delBtn = UiKit.SecondaryButton(activity, theme, "Remove", () =>
                {
                    new AlertDialog.Builder(activity)
                        .SetTitle($"Remove {mod.Name}?")
                        .SetMessage($"Delete folder '{mod.FolderName}' from Mods/?")
                        .SetPositiveButton("Remove", (_, _) =>
                        {
                            ModManagerService.DeleteMod(mod);
                            activity.ShowToast($"Removed {mod.Name}");
                            activity.RefreshCurrentTab();
                        })
                        .SetNegativeButton("Cancel", (_, _) => { })
                        .Show();
                }, danger: true);
                var dlp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent);
                dlp.LeftMargin = UiKit.Dp(activity, 8);
                delBtn.LayoutParameters = dlp;
                btnRow.AddView(delBtn);
            }

            if (btnRow.ChildCount > 0)
                card.AddView(btnRow);

            root.AddView(card);
        }
    }

    private static void BuildBrowseSection(MainActivity activity, ValleyTheme theme, LinearLayout root)
    {
        var apiKey = ConfigManager.Current.NexusApiKey;

        // Nexus API Key Card
        var keyCard = UiKit.Card(activity, theme, 14, elevated: true);
        var keyRow = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
        keyRow.SetGravity(GravityFlags.CenterVertical);
        var kCol = new LinearLayout(activity) { Orientation = Orientation.Vertical };
        kCol.LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f);
        kCol.AddView(UiKit.TitleText(activity, theme, string.IsNullOrWhiteSpace(apiKey) ? "Connect Nexus Mods API Key" : "Nexus Mods Connected", 14.5f));
        kCol.AddView(UiKit.BodyText(activity, theme,
            string.IsNullOrWhiteSpace(apiKey)
                ? "Add your free Personal API Key to browse live Nexus feeds, view files, and download mods in-app."
                : "Live Nexus feeds & mod file lookup active. Tap to edit or validate your key.", 12f));
        var kBtn = UiKit.SecondaryButton(activity, theme, string.IsNullOrWhiteSpace(apiKey) ? "Set API Key" : "Manage Key",
            () => PromptNexusApiKey(activity, theme));
        keyRow.AddView(kCol);
        keyRow.AddView(kBtn);
        keyCard.AddView(keyRow);
        root.AddView(keyCard);

        // Search by Mod Name, Nexus Mod ID, or Nexus URL
        var searchRow = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
        var srLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        srLp.BottomMargin = UiKit.Dp(activity, 10);
        searchRow.LayoutParameters = srLp;

        var searchInput = UiKit.InputBox(activity, theme, "Search catalog or paste Nexus Mod ID / URL (e.g. 1915)...");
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
            {
                activity.OpenExternalUrl($"https://www.nexusmods.com/stardewvalley/search/?BH=0&gsearch={Uri.EscapeDataString(q)}&gsearchtype=mods");
            }
            else
            {
                activity.RefreshCurrentTab();
            }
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
                    catch (Exception ex)
                    {
                        activity.ShowToast($"Nexus fetch failed: {ex.Message}");
                    }
                }
            };
            feedRow.AddView(pill);
        }
        root.AddView(feedRow);

        // Essential Controls Pack Banner (explains why Cinderbox Pack is needed & lets user install/update!)
        var packCard = UiKit.Card(activity, theme, 16);
        packCard.AddView(UiKit.TitleText(activity, theme, "Essential Controls & Touch Fixes Pack (v11)", 15.5f));
        packCard.AddView(UiKit.BodyText(activity, theme,
            "Includes CinderTap (Tap-to-Move, auto-gates, queued fertilizer), LetMeRemap (controller & hotkey rebinding), " +
            "UI Info Suite 2 Redux, SoManyToolbars, SoManyButtons, and 11 mobile/touch patches (HorseHitbox, FishingBar, " +
            "ElevatorScale, ZoomRange, BetterShopMenu, BetterShippingMenu, CarpenterTouch, CaveLevels, DayTimeMoneyBox, Tooltips, BetterKeyboard).", 12.5f));
        var pRow = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
        var prLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        prLp.TopMargin = UiKit.Dp(activity, 10);
        pRow.LayoutParameters = prLp;
        pRow.AddView(UiKit.PrimaryButton(activity, theme, "Install / Update Pack", () => activity.RunInstallEssentialPack()));
        packCard.AddView(pRow);
        root.AddView(packCard);

        // Render mod catalog cards
        var installedNexusIds = new HashSet<int>(ModManagerService.ScanInstalledMods().Where(m => m.NexusModId.HasValue).Select(m => m.NexusModId!.Value));
        foreach (var item in _cachedFeed)
        {
            bool installed = installedNexusIds.Contains(item.ModId);
            var card = UiKit.Card(activity, theme, 14);
            var top = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
            top.SetGravity(GravityFlags.CenterVertical);

            var col = new LinearLayout(activity) { Orientation = Orientation.Vertical };
            col.LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f);
            col.AddView(UiKit.TitleText(activity, theme, item.Name + (installed ? "  ✓" : ""), 15f));
            col.AddView(UiKit.BodyText(activity, theme, $"by {item.Author}  •  Nexus #{item.ModId}" + (string.IsNullOrEmpty(item.Version) ? "" : $"  •  v{item.Version}"), 11.5f, muted: true));
            if (!string.IsNullOrWhiteSpace(item.Summary))
            {
                var sum = UiKit.BodyText(activity, theme, item.Summary, 12.5f);
                sum.SetPadding(0, UiKit.Dp(activity, 4), UiKit.Dp(activity, 8), 0);
                col.AddView(sum);
            }

            var dlBtn = installed
                ? UiKit.SecondaryButton(activity, theme, "Files", () => OpenNexusModSheet(activity, theme, item))
                : UiKit.PrimaryButton(activity, theme, "Get", () => OpenNexusModSheet(activity, theme, item));

            top.AddView(col);
            top.AddView(dlBtn);
            card.AddView(top);
            root.AddView(card);
        }
    }

    private static void PromptNexusApiKey(MainActivity activity, ValleyTheme theme)
    {
        var box = new LinearLayout(activity) { Orientation = Orientation.Vertical };
        int p = UiKit.Dp(activity, 18);
        box.SetPadding(p, p, p, p);
        box.AddView(UiKit.BodyText(activity, theme, "Get your free Personal API Key at nexusmods.com/users/myaccount?tab=api+access", 12.5f));
        var et = UiKit.InputBox(activity, theme, "Paste Nexus Mods API key...", ConfigManager.Current.NexusApiKey);
        var eLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        eLp.TopMargin = UiKit.Dp(activity, 10);
        et.LayoutParameters = eLp;
        box.AddView(et);

        new AlertDialog.Builder(activity)
            .SetTitle("Nexus Mods API Key")
            .SetView(box)
            .SetPositiveButton("Save & Verify", async (_, _) =>
            {
                var key = (et.Text ?? "").Trim();
                ConfigManager.Current.NexusApiKey = key;
                ConfigManager.Save();
                if (!string.IsNullOrEmpty(key))
                {
                    var (valid, user, premium) = await ModManagerService.ValidateNexusApiKeyAsync(key);
                    activity.ShowToast(valid
                        ? $"Signed in as {user} ({(premium ? "Premium — direct download enabled" : "Free account")})"
                        : "Key saved, but validation failed — double check your API key.");
                }
                activity.RefreshCurrentTab();
            })
            .SetNeutralButton("Get Key in Browser", (_, _) => activity.OpenExternalUrl("https://www.nexusmods.com/users/myaccount?tab=api+access"))
            .SetNegativeButton("Cancel", (_, _) => { })
            .Show();
    }

    private static async void OpenNexusModSheet(MainActivity activity, ValleyTheme theme, NexusModSummary mod)
    {
        var apiKey = ConfigManager.Current.NexusApiKey;
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            new AlertDialog.Builder(activity)
                .SetTitle(mod.Name)
                .SetMessage($"{mod.Summary}\n\nOpen this mod on Nexus Mods to download its .zip archive, then tap '+ Install Archive' in Valley Duo (or add your Nexus API key for direct browsing & Premium one-tap downloads).")
                .SetPositiveButton("Open on Nexus Mods", (_, _) => activity.OpenExternalUrl(mod.NexusUrl))
                .SetNeutralButton("Set API Key", (_, _) => PromptNexusApiKey(activity, theme))
                .SetNegativeButton("Close", (_, _) => { })
                .Show();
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

            var labels = files.Select(f => $"{f.Name} (v{f.Version}, {f.SizeKb / 1024.0:F1} MB) [{f.CategoryName}]").ToArray();
            new AlertDialog.Builder(activity)
                .SetTitle($"Download {mod.Name}")
                .SetItems(labels, async (_, e) =>
                {
                    var chosen = files[e.Which];
                    try
                    {
                        var link = await ModManagerService.GetNexusDownloadLinkAsync(mod.ModId, chosen.FileId, apiKey);
                        if (string.IsNullOrWhiteSpace(link))
                        {
                            // Free Nexus accounts require browser download — open exact file download page!
                            activity.ShowToast("Free Nexus accounts download via browser — once saved, use '+ Install Archive'.");
                            activity.OpenExternalUrl($"{mod.NexusUrl}?tab=files&file_id={chosen.FileId}");
                            return;
                        }

                        var prog = new Progress<string>(msg => activity.ShowToast(msg));
                        var installed = await ModManagerService.DownloadAndInstallFromUrlAsync(link, chosen.FileName, prog);
                        activity.ShowToast($"Installed: {string.Join(", ", installed)}");
                        activity.RefreshCurrentTab();
                    }
                    catch (Exception ex)
                    {
                        activity.ShowToast($"Download failed: {ex.Message}");
                    }
                })
                .SetNeutralButton("Open Web Page", (_, _) => activity.OpenExternalUrl(mod.NexusUrl))
                .SetNegativeButton("Cancel", (_, _) => { })
                .Show();
        }
        catch (Exception ex)
        {
            activity.ShowToast($"Could not fetch files: {ex.Message}");
            activity.OpenExternalUrl(mod.NexusUrl);
        }
    }
}
