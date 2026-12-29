using System;
using System.Collections.Generic;
using System.Linq;
using Android.Graphics;
using Android.Views;
using Android.Widget;
using ValleyDuo.Services;

namespace ValleyDuo.UI;

/// <summary>The Saves page and the Game log page, which share one tab.</summary>
public static class SavesAndLogsView
{
    public static bool ShowingLogs { get; set; }
    private static string _logFilter = "simple"; // simple, all, errors, warnings
    private static List<CloudSaveSlotStatus>? _cloudSlots;

    public static View Build(MainActivity activity, ValleyTheme theme)
    {
        var scroll = UiKit.ScrollContainer(activity, theme, out var root);
        root.AddView(SettingRows.Choice(activity, theme, new[] { ("saves", "Saves"), ("logs", "Game log") },
            ShowingLogs ? "logs" : "saves", "sav:tab_", (id, key) =>
            {
                ShowingLogs = id == "logs";
                activity.RefreshCurrentTab(preserveState: false, explicitFocusKey: key);
            }), new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

        if (!ShowingLogs)
            BuildSavesSection(activity, theme, root);
        else
            BuildLogsSection(activity, theme, root);
        return scroll;
    }

    private static void Group(MainActivity activity, ValleyTheme theme, LinearLayout root, string title, params View?[] rows)
    {
        root.AddView(SettingRows.GroupTitle(activity, theme, title));
        SettingRows.AddRows(root, theme, rows);
    }

    /// <summary>A row with its own buttons on the right, for things that offer more than one action.</summary>
    private static View ButtonRow(MainActivity activity, ValleyTheme theme, string title, string detail, Color? detailColor, params View?[] buttons)
    {
        var row = UiKit.PlainRow(activity, theme, null, title, detail, detailColor: detailColor, stacked: true);
        foreach (var button in buttons)
        {
            if (button == null) continue;
            row.AddView(button, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent) { LeftMargin = UiKit.Dp(activity, 8) });
        }
        return row;
    }

    private static void BuildSavesSection(MainActivity activity, ValleyTheme theme, LinearLayout root)
    {
        bool signedIn = SteamCloudSyncService.HasSavedSteamSession;
        var cloud = new List<View?>
        {
            signedIn
                ? SettingRows.Action(activity, theme, "Compare with Steam Cloud", "Shows which farms are newer here or on your PC", "Compare", () => CompareWithCloud(activity), "sav:compare", filled: true)
                : SettingRows.Action(activity, theme, "Not signed in", "Sign in to share farms with your PC and Steam Deck", "Sign in", () => activity.OpenSteamSignInDialog(), "sav:signin", filled: true)
        };
        foreach (var cs in _cloudSlots ?? new())
        {
            var (state, color) = cs.State switch
            {
                CloudSyncState.InSync => ("The same here and in Steam Cloud", theme.Success),
                CloudSyncState.CloudNewer => ("Newer in Steam Cloud", theme.Warning),
                CloudSyncState.CloudOnly => ("Only in Steam Cloud", theme.TextSecondary),
                CloudSyncState.LocalNewer => ("Newer on this device", theme.Warning),
                CloudSyncState.LocalOnly => ("Only on this device", theme.TextSecondary),
                CloudSyncState.Conflict => ("Changed in both places", theme.Danger),
                _ => ("Couldn't compare", theme.TextSecondary)
            };
            var times = new List<string>();
            if (cs.LocalTimestamp is { } local) times.Add($"here {local.LocalDateTime:d MMM HH:mm}");
            if (cs.CloudTimestamp is { } remote) times.Add($"cloud {remote.LocalDateTime:d MMM HH:mm}");
            cloud.Add(ButtonRow(activity, theme, cs.FolderName, times.Count > 0 ? $"{state}: {string.Join(", ", times)}" : state, theme.Parse(color),
                cs.CloudFiles.Count > 0 ? UiKit.SecondaryButton(activity, theme, "Download", () => CheckThenConfirm(activity, cs.FolderName, push: false), focusKey: $"sav:pull_{cs.FolderName}") : null,
                cs.LocalTimestamp.HasValue ? UiKit.SecondaryButton(activity, theme, "Upload", () => CheckThenConfirm(activity, cs.FolderName, push: true), focusKey: $"sav:push_{cs.FolderName}") : null));
        }
        if (signedIn)
            cloud.Add(SettingRows.Action(activity, theme, SteamAuthService.SignedInAccount, "Steam account", "Switch", () => activity.OpenSteamSignInDialog(), "sav:switch"));
        Group(activity, theme, root, "Steam Cloud", cloud.ToArray());

        var saves = SaveManagerService.ListSaves();
        Group(activity, theme, root, "Farms on this device", saves.Count == 0
            ? new View?[] { SettingRows.Info(activity, theme, "No farms yet", "Start one in the game, or download one from Steam Cloud") }
            : saves.Select(save => (View?)ButtonRow(activity, theme, $"{save.FarmName}, {save.FarmerName}",
                $"{save.Season} {save.Day}, Year {save.Year}. {save.Money:N0}g, {save.PlayTimeFormatted} played. Saved {save.LastModified:d MMM yyyy HH:mm}.", null,
                UiKit.SecondaryButton(activity, theme, "Back up", () => BackUpFarm(activity, save), focusKey: $"sav:backup_{save.FolderName}"),
                signedIn ? UiKit.SecondaryButton(activity, theme, "Upload", () => CheckThenConfirm(activity, save.FolderName, push: true), focusKey: $"sav:upload_{save.FolderName}") : null)).ToArray());

        Group(activity, theme, root, "Backups",
            saves.Count > 0 ? SettingRows.Action(activity, theme, "Back up every farm", "Keeps a copy on this device", "Back up", () => BackUpAll(activity), "sav:backup_all") : null,
            SettingRows.Action(activity, theme, "Restore a backup", "What you have now is backed up first", "Choose", () => PromptRestoreBackup(activity), "sav:restore"),
            AppPaths.HasCinderboxSaves ? SettingRows.Action(activity, theme, "Import from Cinderbox", "Copies the farms you have there", "Import", () => activity.PromptImportCinderboxSavesOnly(), "sav:import_cb") : null,
            SettingRows.Info(activity, theme, "Folder", AppPaths.Saves));
    }

    private static async void CompareWithCloud(MainActivity activity)
    {
        var (dlg, _, _, _) = UiKit.ShowProgressModal(activity, "Steam Cloud", "Connecting to Steam Cloud...");
        try
        {
            _cloudSlots = await SteamCloudSyncService.InspectCloudSavesAsync();
            dlg.Dismiss();
            if (_cloudSlots.Count == 0) activity.ShowToast("There are no farms here or in Steam Cloud yet.");
            activity.RefreshCurrentTab();
        }
        catch (Exception ex)
        {
            dlg.Dismiss();
            UiKit.ShowMessageModal(activity, "Steam Cloud didn't answer", ex.Message);
        }
    }

    private static async void BackUpFarm(MainActivity activity, SaveSlotInfo save)
    {
        try
        {
            await SaveManagerService.BackupSingleSaveAsync(save);
            activity.ShowToast($"{save.FarmName} is backed up.");
        }
        catch (Exception ex) { UiKit.ShowMessageModal(activity, "Couldn't back up", ex.Message); }
    }

    private static async void BackUpAll(MainActivity activity)
    {
        try
        {
            await SaveManagerService.BackupAllSavesAsync();
            activity.ShowToast("Every farm is backed up.");
        }
        catch (Exception ex) { UiKit.ShowMessageModal(activity, "Couldn't back up", ex.Message); }
    }

    /// <summary>
    /// Looks at Steam Cloud before asking, so the question is about what is there now and not what was
    /// there when the list was last loaded.
    /// </summary>
    private static async void CheckThenConfirm(MainActivity activity, string folderName, bool push)
    {
        if (!push && WarnIfGameIsOpen(activity)) return;
        var (dlg, _, _, _) = UiKit.ShowProgressModal(activity, "Steam Cloud", $"Comparing {folderName} with Steam Cloud...");
        try
        {
            _cloudSlots = await SteamCloudSyncService.InspectCloudSavesAsync();
            dlg.Dismiss();
            activity.RefreshCurrentTab();
            var cs = _cloudSlots.FirstOrDefault(c => c.FolderName.Equals(folderName, StringComparison.OrdinalIgnoreCase));
            if (cs == null)
                UiKit.ShowMessageModal(activity, "Farm not found", $"'{folderName}' is no longer on this device or in Steam Cloud.");
            else if (cs.State == CloudSyncState.InSync)
                UiKit.ShowMessageModal(activity, "Already the same", $"'{cs.FolderName}' is the same here and in Steam Cloud.");
            else if (push && cs.State == CloudSyncState.CloudOnly)
                UiKit.ShowMessageModal(activity, "Nothing to upload", $"'{cs.FolderName}' is not on this device.");
            else if (!push && cs.State == CloudSyncState.LocalOnly)
                UiKit.ShowMessageModal(activity, "Nothing to download", $"'{cs.FolderName}' is not in Steam Cloud.");
            else
                ConfirmCloudTransfer(activity, cs, push);
        }
        catch (Exception ex)
        {
            dlg.Dismiss();
            UiKit.ShowMessageModal(activity, "Steam Cloud didn't answer", ex.Message);
        }
    }

    private static void ConfirmCloudTransfer(MainActivity activity, CloudSaveSlotStatus cs, bool push)
    {
        var target = push ? "Steam Cloud" : "this device";
        bool replaces = push ? cs.CloudTimestamp.HasValue : cs.LocalTimestamp.HasValue;
        bool targetNewer = cs.State == (push ? CloudSyncState.CloudNewer : CloudSyncState.LocalNewer);
        bool risky = targetNewer || cs.State == CloudSyncState.Conflict;

        var text = push
            ? "Upload the save on this device to Steam Cloud, for your PC and Steam Deck?"
            : "Download this save from Steam Cloud to this device?";
        if (replaces)
        {
            text += $"\n\nThis device: {cs.LocalTimestamp?.LocalDateTime:MMM d, HH:mm}\nSteam Cloud: {cs.CloudTimestamp?.LocalDateTime:MMM d, HH:mm}";
            if (targetNewer)
                text += $"\n\nWarning: the save on {target} is NEWER. Continuing replaces it with the older one.";
            else if (cs.State == CloudSyncState.Conflict)
                text += $"\n\nWarning: both copies may have progress the other one doesn't. Continuing keeps only the one from {(push ? "this device" : "Steam Cloud")}.";
            else if (!cs.SyncedBefore)
                text += $"\n\nValley Duo hasn't synced this save before, so it can only compare dates. Make sure you haven't made separate progress on {(push ? "your PC" : "this device")}.";
            text += $"\n\nThe save on {target} is backed up first. You can get it back with Restore a backup.";
        }

        UiKit.ShowConfirmModal(
            activity,
            $"{(push ? "Upload" : "Download")} '{cs.FolderName}'?",
            text,
            risky ? "Replace anyway" : push ? "Upload" : "Download",
            async () =>
            {
                if (!push && WarnIfGameIsOpen(activity)) return;
                var (dlg, _, msgTv, _) = UiKit.ShowProgressModal(activity, push ? "Uploading" : "Downloading", "Connecting to Steam Cloud...");
                try
                {
                    var prog = new Progress<string>(m => msgTv.Text = m);
                    if (push) await SteamCloudSyncService.PushSaveToCloudAsync(cs, prog);
                    else await SteamCloudSyncService.PullSaveFromCloudAsync(cs, prog);
                }
                catch (Exception ex)
                {
                    dlg.Dismiss();
                    UiKit.ShowMessageModal(activity, push ? "Couldn't upload" : "Couldn't download", ex.Message);
                    return;
                }

                // The transfer is done. A failure to reload the list must not look like a failed sync.
                try { _cloudSlots = await SteamCloudSyncService.InspectCloudSavesAsync(); }
                catch { _cloudSlots = null; }
                dlg.Dismiss();
                activity.ShowToast(push ? $"Uploaded '{cs.FolderName}' to Steam Cloud." : $"Downloaded '{cs.FolderName}' from Steam Cloud.");
                activity.RefreshCurrentTab();
            },
            danger: risky);
    }

    /// <summary>A running game would write its own copy over a save that was just replaced.</summary>
    private static bool WarnIfGameIsOpen(MainActivity activity)
    {
        var manager = (Android.App.ActivityManager?)activity.GetSystemService(Android.Content.Context.ActivityService);
        if (manager?.RunningAppProcesses?.Any(p => p.ProcessName == $"{activity.PackageName}:game") != true) return false;
        UiKit.ShowMessageModal(activity, "Close Stardew Valley first",
            "The game is still open and could write over the save you are replacing. Quit it, then try again.");
        return true;
    }

    private static void PromptRestoreBackup(MainActivity activity)
    {
        var backups = SaveManagerService.ListBackups();
        if (backups.Count == 0)
        {
            activity.ShowToast("There are no backups yet.");
            return;
        }
        var opts = backups.Select(b => new ActionMenuOption(
            b.FileName,
            $"{b.SizeBytes / 1024} KB, {b.CreatedAt:d MMM yyyy HH:mm}",
            () => ConfirmRestoreBackup(activity, b))).ToList();

        UiKit.ShowActionMenu(activity, "Restore a backup", "Pick the one you want back", opts);
    }

    private static async void ConfirmRestoreBackup(MainActivity activity, SaveBackupInfo backup)
    {
        if (WarnIfGameIsOpen(activity)) return;
        RestorePreview preview;
        try { preview = await SaveManagerService.PreviewRestoreAsync(backup.FilePath); }
        catch (Exception ex)
        {
            UiKit.ShowMessageModal(activity, "Can't read this backup", ex.Message);
            return;
        }

        var added = preview.Slots.Except(preview.Replaces).ToList();
        var text = $"Backup from {backup.CreatedAt:MMM d, yyyy HH:mm}.";
        if (preview.Replaces.Count > 0)
            text += $"\n\nReplaces your current save:\n{string.Join("\n", preview.Replaces)}\n\nWhat you have now is backed up first, so you can undo this.";
        if (added.Count > 0)
            text += $"\n\nAdds:\n{string.Join("\n", added)}";

        UiKit.ShowConfirmModal(activity, "Restore this backup?", text, "Restore", async () =>
        {
            if (WarnIfGameIsOpen(activity)) return;
            var (dlg, _, _, _) = UiKit.ShowProgressModal(activity, "Restoring", "Backing up current saves, then restoring...");
            try
            {
                var result = await SaveManagerService.RestoreBackupAsync(backup.FilePath);
                dlg.Dismiss();
                activity.RefreshCurrentTab();
                if (result.Skipped.Count > 0)
                    UiKit.ShowMessageModal(activity, "Partly restored",
                        $"Restored:\n{string.Join("\n", result.Restored)}\n\nSkipped, because the copy in the backup is incomplete:\n{string.Join("\n", result.Skipped)}");
                else
                    activity.ShowToast("Backup restored.");
            }
            catch (Exception ex)
            {
                dlg.Dismiss();
                UiKit.ShowMessageModal(activity, "Couldn't restore", ex.Message);
            }
        }, danger: preview.Replaces.Count > 0);
    }

    private static void BuildLogsSection(MainActivity activity, ValleyTheme theme, LinearLayout root)
    {
        var summary = LogService.ReadLatestLog(1200);

        AddCrashCard(activity, theme, root);
        if (summary.Exists)
        {
            Group(activity, theme, root, "Get help",
                SettingRows.Action(activity, theme, "Upload the log", "Puts it on smapi.io and copies a link you can send to someone", "Upload", () => UploadLog(activity, theme), "log:upload"),
                SettingRows.Action(activity, theme, "Share the file", "Sends the log with another app", "Share", () => activity.ShareLatestSmapiLog(), "log:share"));
        }

        root.AddView(SettingRows.GroupTitle(activity, theme, "Last game"));
        if (!summary.Exists)
        {
            SettingRows.AddRows(root, theme, SettingRows.Info(activity, theme, "Nothing here yet", "The log appears after you play for the first time"));
            return;
        }
        root.AddView(SettingRows.Choice(activity, theme,
            new[] { ("simple", "In plain words"), ("errors", "Errors"), ("warnings", "Warnings"), ("all", "Everything") }, _logFilter, "log:filter_", (id, key) =>
            {
                _logFilter = id;
                activity.RefreshCurrentTab(preserveState: true, explicitFocusKey: key);
            }), new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent) { BottomMargin = UiKit.Dp(activity, 8) });

        var logCard = UiKit.Card(activity, theme, 12);
        if (_logFilter == "simple")
        {
            BuildProblemCards(activity, theme, root, summary);
            return;
        }

        var entries = summary.Entries.Where(e => _logFilter switch
        {
            "errors" => e.Level == SmapiLogLevel.Error,
            "warnings" => e.Level == SmapiLogLevel.Warn || e.Level == SmapiLogLevel.Error,
            _ => true
        }).TakeLast(250);

        foreach (var e in entries)
        {
            var tv = new TextView(activity)
            {
                Text = e.RawLine,
                TextSize = 11f
            };
            tv.SetTypeface(Typeface.Monospace, TypefaceStyle.Normal);
            tv.SetTextColor(e.Level switch
            {
                SmapiLogLevel.Error => theme.Parse(theme.Danger),
                SmapiLogLevel.Warn => theme.Parse(theme.Warning),
                SmapiLogLevel.Alert => theme.Parse(theme.Primary),
                SmapiLogLevel.Trace or SmapiLogLevel.Debug => theme.Parse(theme.TextMuted),
                _ => theme.Parse(theme.TextSecondary)
            });
            tv.SetPadding(0, 2, 0, 2);
            logCard.AddView(tv);
        }
        root.AddView(logCard);
        UiKit.AnimateRiseUp(logCard, 0);
    }

    private static async void UploadLog(MainActivity activity, ValleyTheme theme)
    {
        var (dlg, _, _, _) = UiKit.ShowProgressModal(activity, "Game log", "Uploading to smapi.io...");
        try
        {
            var url = await LogService.UploadToSmapiIoAsync();
            dlg.Dismiss();
            activity.CopyToClipboard("SMAPI Log URL", url);
            UiKit.ShowModal(activity, "Log uploaded", "The link is copied", (body, _) => body.AddView(UiKit.BodyText(activity, theme, url, 13.5f)),
                new[]
                {
                    new ModalAction("Done", () => { }),
                    new ModalAction("Open", () => activity.OpenExternalUrl(url), Primary: true)
                });
        }
        catch (Exception ex)
        {
            dlg.Dismiss();
            UiKit.ShowMessageModal(activity, "Couldn't upload", ex.Message);
        }
    }

    private const int MaxProblemCards = 40;

    private static void BuildProblemCards(MainActivity activity, ValleyTheme theme, LinearLayout root, SmapiLogSummary summary)
    {
        var counts = LogExplainer.CountText(summary.ErrorCount, summary.WarningCount);
        var intro = UiKit.Card(activity, theme, 14, elevated: true);
        intro.AddView(UiKit.TitleText(activity, theme, counts.Length == 0 ? "No problems found" : counts, 15.5f));
        var when = UiKit.BodyText(activity, theme, $"From your last game on {summary.LastModified:d MMM, HH:mm}", 12f, muted: true);
        when.SetPadding(0, UiKit.Dp(activity, 3), 0, 0);
        intro.AddView(when);
        root.AddView(intro);
        UiKit.AnimateRiseUp(intro, 0);

        int index = 1;
        foreach (var p in summary.Problems.Take(MaxProblemCards))
        {
            var card = BuildProblemCard(activity, theme, p, p.Title, $"log:problem_{index}", () => ShowProblemDetails(activity, theme, p));
            root.AddView(card);
            UiKit.AnimateRiseUp(card, Math.Min(index++, 8));
        }

        int hidden = summary.Problems.Count - MaxProblemCards;
        if (hidden > 0)
            root.AddView(UiKit.BodyText(activity, theme, $"{hidden} more in the full log.", 12f, muted: true));
    }

    private static LinearLayout BuildProblemCard(
        MainActivity activity, ValleyTheme theme, LogProblem p, string title, string focusKey, Action onDetails, params View[] extraButtons)
    {
        var accent = theme.Parse(p.Severity switch
        {
            LogProblemSeverity.Error => theme.Danger,
            LogProblemSeverity.Warning => theme.Warning,
            _ => theme.TextMuted
        });

        var card = UiKit.Card(activity, theme, 14);
        var head = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
        head.SetGravity(GravityFlags.CenterVertical);

        var label = p.Severity switch
        {
            LogProblemSeverity.Error => "Error",
            LogProblemSeverity.Warning => "Warning",
            _ => "Good to know"
        };
        var severity = UiKit.BodyText(activity, theme, p.Count > 1 ? $"{label}, {p.Count} times" : label, 12.5f);
        severity.SetTextColor(accent);

        var titleTv = UiKit.TitleText(activity, theme, title, 14.5f);
        var tLp = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f);
        tLp.RightMargin = UiKit.Dp(activity, 10);
        var names = new LinearLayout(activity) { Orientation = Orientation.Vertical, LayoutParameters = tLp };
        names.AddView(titleTv);
        names.AddView(severity);
        head.AddView(names);
        head.AddView(UiKit.SecondaryButton(activity, theme, "Details", onDetails, focusKey: focusKey));
        foreach (var button in extraButtons)
        {
            var bLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent);
            bLp.LeftMargin = UiKit.Dp(activity, 6);
            head.AddView(button, bLp);
        }
        card.AddView(head);

        var meaning = UiKit.BodyText(activity, theme, p.Meaning, 13f);
        meaning.SetPadding(0, UiKit.Dp(activity, 8), 0, 0);
        meaning.SetLineSpacing(0f, 1.2f);
        card.AddView(meaning);

        var fix = UiKit.BodyText(activity, theme, p.Fix, 13f);
        fix.SetTextColor(theme.Parse(theme.TextPrimary));
        fix.SetPadding(0, UiKit.Dp(activity, 6), 0, 0);
        fix.SetLineSpacing(0f, 1.2f);
        card.AddView(fix);
        return card;
    }

    private static void ShowProblemDetails(MainActivity activity, ValleyTheme theme, LogProblem p)
    {
        const int maxShown = 4000;
        var shown = p.RawText.Length > maxShown ? p.RawText[..maxShown] + "..." : p.RawText;
        UiKit.ShowModal(activity, p.Title, "What the log says", (body, _) =>
        {
            var tv = new TextView(activity) { Text = shown, TextSize = 11f };
            tv.SetTypeface(Typeface.Monospace, TypefaceStyle.Normal);
            tv.SetTextColor(theme.Parse(theme.TextSecondary));
            body.AddView(tv);
        }, new[]
        {
            new ModalAction("Copy", () =>
            {
                activity.CopyToClipboard("Valley Duo Log", p.RawText);
                activity.ShowToast("Copied.");
            }, DismissOnClick: false),
            new ModalAction("Done", () => { }, Primary: true)
        });
    }

    /// <summary>Shows last-crash.txt in plain words if the game failed to start.</summary>
    private static void AddCrashCard(MainActivity activity, ValleyTheme theme, LinearLayout root)
    {
        var crashFile = System.IO.Path.Combine(AppPaths.Logs, "last-crash.txt");
        string crashText;
        DateTime when;
        try
        {
            if (!System.IO.File.Exists(crashFile)) return;
            crashText = System.IO.File.ReadAllText(crashFile);
            when = System.IO.File.GetLastWriteTime(crashFile);
        }
        catch { return; }
        if (string.IsNullOrWhiteSpace(crashText)) return;

        var problem = LogExplainer.ExplainCrash(crashText);
        var clear = UiKit.SecondaryButton(activity, theme, "Clear", () =>
        {
            try { System.IO.File.Delete(crashFile); } catch { }
            activity.RefreshCurrentTab();
        }, focusKey: "log:crash_clear");
        var card = BuildProblemCard(activity, theme, problem, $"{problem.Title} ({when:d MMM, HH:mm})", "log:crash_details",
            () => ShowProblemDetails(activity, theme, problem), clear);
        root.AddView(card);
        UiKit.AnimateRiseUp(card, 0);
    }
}
