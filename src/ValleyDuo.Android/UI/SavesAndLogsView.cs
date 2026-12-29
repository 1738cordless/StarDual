using System;
using System.Collections.Generic;
using System.Linq;
using Android.Graphics;
using Android.Views;
using Android.Widget;
using ValleyDuo.Services;

namespace ValleyDuo.UI;

/// <summary>
/// Combined Saves + Steam Cloud Sync & SMAPI Log Viewer screen.
/// Uses custom themed Valley Duo modals (zero stock Android AlertDialogs) and staggered rise-up cards.
/// </summary>
public static class SavesAndLogsView
{
    public static bool ShowingLogs { get; set; }
    private static string _logFilter = "simple"; // simple, all, errors, warnings
    private static List<CloudSaveSlotStatus>? _cloudSlots;

    public static View Build(MainActivity activity, ValleyTheme theme)
    {
        var scroll = UiKit.ScrollContainer(activity, theme, out var root);

        var segRow = UiKit.GridRow(activity, bottomMarginDp: 8);

        var savesBtn = !ShowingLogs
            ? UiKit.PrimaryButton(activity, theme, "Saves & Steam Cloud", () => { ShowingLogs = false; activity.RefreshCurrentTab(preserveState: false, explicitFocusKey: "sav:tab_saves"); }, icon: UiIconKind.Saves, focusKey: "sav:tab_saves")
            : UiKit.SecondaryButton(activity, theme, "Saves & Steam Cloud", () => { ShowingLogs = false; activity.RefreshCurrentTab(preserveState: false, explicitFocusKey: "sav:tab_saves"); }, icon: UiIconKind.Saves, focusKey: "sav:tab_saves");
        savesBtn.LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f);

        var logsBtn = ShowingLogs
            ? UiKit.PrimaryButton(activity, theme, "SMAPI Log", () => { ShowingLogs = true; activity.RefreshCurrentTab(preserveState: false, explicitFocusKey: "sav:tab_logs"); }, icon: UiIconKind.Log, focusKey: "sav:tab_logs")
            : UiKit.SecondaryButton(activity, theme, "SMAPI Log", () => { ShowingLogs = true; activity.RefreshCurrentTab(preserveState: false, explicitFocusKey: "sav:tab_logs"); }, icon: UiIconKind.Log, focusKey: "sav:tab_logs");
        var lLp = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f);
        lLp.LeftMargin = UiKit.Dp(activity, 10);
        logsBtn.LayoutParameters = lLp;

        segRow.AddView(savesBtn);
        segRow.AddView(logsBtn);
        root.AddView(segRow);

        if (!ShowingLogs)
            BuildSavesSection(activity, theme, root);
        else
            BuildLogsSection(activity, theme, root);

        return scroll;
    }

    private static void BuildSavesSection(MainActivity activity, ValleyTheme theme, LinearLayout root)
    {
        // 1. Steam Cloud Sync Card
        var cloudCard = UiKit.Card(activity, theme, 16, elevated: true);
        cloudCard.AddView(UiKit.TitleText(activity, theme, "Steam Cloud Save Sync", 16f));
        cloudCard.AddView(UiKit.BodyText(activity, theme,
            SteamCloudSyncService.HasSavedSteamSession
                ? $"Signed in as {SteamAuthService.SignedInAccount}. Pull PC saves from Steam Cloud or push Android progress back with automatic pre-sync backups."
                : "Sign in with your Steam account to sync Stardew Valley saves between PC, Steam Deck, and Valley Duo.",
            12.5f));

        var cloudBtnRow = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
        var cbLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        cbLp.TopMargin = UiKit.Dp(activity, 12);
        cloudBtnRow.LayoutParameters = cbLp;

        if (SteamCloudSyncService.HasSavedSteamSession)
        {
            cloudBtnRow.AddView(UiKit.PrimaryButton(activity, theme, "Check Steam Cloud", async () =>
            {
                var (dlg, _, msgTv, _) = UiKit.ShowProgressModal(activity, "Steam Cloud", "Connecting to Steam Cloud...");
                try
                {
                    _cloudSlots = await SteamCloudSyncService.InspectCloudSavesAsync();
                    dlg.Dismiss();
                    activity.ShowToast($"Found {_cloudSlots.Count} save slot(s) across Cloud & Local.");
                    activity.RefreshCurrentTab();
                }
                catch (Exception ex)
                {
                    dlg.Dismiss();
                    UiKit.ShowMessageModal(activity, "Steam Cloud Error", ex.Message);
                }
            }));

            var switchBtn = UiKit.SecondaryButton(activity, theme, "Switch Account", () => activity.OpenSteamSignInDialog());
            var swLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent);
            swLp.LeftMargin = UiKit.Dp(activity, 8);
            switchBtn.LayoutParameters = swLp;
            cloudBtnRow.AddView(switchBtn);
        }
        else
        {
            cloudBtnRow.AddView(UiKit.PrimaryButton(activity, theme, "Sign in with Steam", () => activity.OpenSteamSignInDialog()));
        }

        cloudCard.AddView(cloudBtnRow);

        // Render Cloud Sync comparison rows if fetched
        if (_cloudSlots != null && _cloudSlots.Count > 0)
        {
            cloudCard.AddView(UiKit.Divider(activity, theme));
            foreach (var cs in _cloudSlots)
            {
                var row = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
                row.SetGravity(GravityFlags.CenterVertical);
                row.SetPadding(0, UiKit.Dp(activity, 6), 0, UiKit.Dp(activity, 6));

                var info = new LinearLayout(activity) { Orientation = Orientation.Vertical };
                info.LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f);

                var namePillRow = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
                namePillRow.SetGravity(GravityFlags.CenterVertical);
                namePillRow.AddView(UiKit.TitleText(activity, theme, cs.FolderName, 14f));
                var stateBg = cs.State switch
                {
                    CloudSyncState.InSync => theme.Parse(theme.Success),
                    CloudSyncState.CloudNewer or CloudSyncState.CloudOnly => theme.Parse(theme.Primary),
                    CloudSyncState.LocalNewer => theme.Parse(theme.Warning),
                    CloudSyncState.Conflict => theme.Parse(theme.Danger),
                    _ => theme.Parse(theme.Surface)
                };
                var stateFg = cs.State == CloudSyncState.LocalOnly ? theme.Parse(theme.TextSecondary) : theme.Parse(theme.PrimaryText);
                var pill = UiKit.Pill(activity, cs.StateLabel, stateBg, stateFg);
                var pLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent);
                pLp.LeftMargin = UiKit.Dp(activity, 8);
                pill.LayoutParameters = pLp;
                namePillRow.AddView(pill);
                info.AddView(namePillRow);

                string times = "";
                if (cs.CloudTimestamp.HasValue) times += $"Cloud: {cs.CloudTimestamp.Value.LocalDateTime:MMM d HH:mm}";
                if (cs.LocalTimestamp.HasValue) times += (times.Length > 0 ? "  •  " : "") + $"Local: {cs.LocalTimestamp.Value.LocalDateTime:MMM d HH:mm}";
                info.AddView(UiKit.BodyText(activity, theme, times, 11.5f));
                row.AddView(info);

                if (cs.CloudFiles.Count > 0)
                {
                    var pullBtn = UiKit.SecondaryButton(activity, theme, "Pull", () => CheckThenConfirm(activity, cs.FolderName, push: false));
                    row.AddView(pullBtn);
                }
                if (cs.LocalTimestamp.HasValue)
                {
                    var pushBtn = UiKit.SecondaryButton(activity, theme, "Push", () => CheckThenConfirm(activity, cs.FolderName, push: true));
                    var plp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent);
                    plp.LeftMargin = UiKit.Dp(activity, 6);
                    pushBtn.LayoutParameters = plp;
                    row.AddView(pushBtn);
                }

                cloudCard.AddView(row);
            }
        }
        root.AddView(cloudCard);
        UiKit.AnimateRiseUp(cloudCard, 0);

        // 2. Local Saves & Backups Bar
        root.AddView(UiKit.SectionHeader(activity, theme, "Local Saves (/ValleyDuo/desktop/Saves)"));
        var toolRow = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
        var tLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        tLp.BottomMargin = UiKit.Dp(activity, 12);
        toolRow.LayoutParameters = tLp;

        toolRow.AddView(UiKit.PrimaryButton(activity, theme, "Backup All", async () =>
        {
            try
            {
                var path = await SaveManagerService.BackupAllSavesAsync();
                activity.ShowToast($"Saved backup: {System.IO.Path.GetFileName(path)}");
                activity.RefreshCurrentTab();
            }
            catch (Exception ex) { activity.ShowToast($"Backup failed: {ex.Message}"); }
        }));

        var restoreBtn = UiKit.SecondaryButton(activity, theme, "Restore Backup", () => PromptRestoreBackup(activity));
        var rLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent);
        rLp.LeftMargin = UiKit.Dp(activity, 8);
        restoreBtn.LayoutParameters = rLp;
        toolRow.AddView(restoreBtn);

        if (AppPaths.HasCinderboxSaves)
        {
            var cbImport = UiKit.SecondaryButton(activity, theme, "Import Cinderbox Saves", () => activity.PromptImportCinderboxSavesOnly(), icon: UiIconKind.Folder, focusKey: "sav:import_cb");
            var cLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent);
            cLp.LeftMargin = UiKit.Dp(activity, 8);
            cbImport.LayoutParameters = cLp;
            toolRow.AddView(cbImport);
        }
        root.AddView(toolRow);

        var saves = SaveManagerService.ListSaves();
        if (saves.Count == 0)
        {
            var empty = UiKit.Card(activity, theme, 18);
            empty.AddView(UiKit.TitleText(activity, theme, "No local saves yet", 15f));
            empty.AddView(UiKit.BodyText(activity, theme, "Start a new farm in Stardew Valley, pull your saves from Steam Cloud, or import them from Cinderbox.", 13f));
            root.AddView(empty);
            UiKit.AnimateRiseUp(empty, 1);
            return;
        }

        for (int i = 0; i < saves.Count; i++)
        {
            var save = saves[i];
            var card = UiKit.Card(activity, theme, 14);
            var row = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
            row.SetGravity(GravityFlags.CenterVertical);

            var col = new LinearLayout(activity) { Orientation = Orientation.Vertical };
            col.LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f);
            col.AddView(UiKit.TitleText(activity, theme, $"{save.FarmerName} — {save.FarmName}", 15.5f));
            col.AddView(UiKit.BodyText(activity, theme, $"{save.Season} {save.Day}, Year {save.Year}  •  {save.Money:N0}g  •  {save.PlayTimeFormatted}", 12.5f));
            col.AddView(UiKit.BodyText(activity, theme, $"Folder: {save.FolderName}  •  Updated {save.LastModified:MMM d, yyyy HH:mm}", 11.5f, muted: true));

            var bakBtn = UiKit.SecondaryButton(activity, theme, "Backup", async () =>
            {
                try
                {
                    var p = await SaveManagerService.BackupSingleSaveAsync(save);
                    activity.ShowToast($"Backed up to {System.IO.Path.GetFileName(p)}");
                }
                catch (Exception ex) { UiKit.ShowMessageModal(activity, "Backup Failed", ex.Message); }
            });

            row.AddView(col);
            row.AddView(bakBtn);

            if (SteamCloudSyncService.HasSavedSteamSession)
            {
                var pushLocalBtn = UiKit.SecondaryButton(activity, theme, "Push Cloud", () => CheckThenConfirm(activity, save.FolderName, push: true));
                var plLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent);
                plLp.LeftMargin = UiKit.Dp(activity, 6);
                pushLocalBtn.LayoutParameters = plLp;
                row.AddView(pushLocalBtn);
            }
            card.AddView(row);
            root.AddView(card);
            UiKit.AnimateRiseUp(card, i + 1);
        }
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
                UiKit.ShowMessageModal(activity, "Save Not Found", $"'{folderName}' is no longer on this device or in Steam Cloud.");
            else if (cs.State == CloudSyncState.InSync)
                UiKit.ShowMessageModal(activity, "Already In Sync", $"'{cs.FolderName}' is the same here and in Steam Cloud.");
            else if (push && cs.State == CloudSyncState.CloudOnly)
                UiKit.ShowMessageModal(activity, "Nothing To Push", $"'{cs.FolderName}' is not on this device.");
            else if (!push && cs.State == CloudSyncState.LocalOnly)
                UiKit.ShowMessageModal(activity, "Nothing To Pull", $"'{cs.FolderName}' is not in Steam Cloud.");
            else
                ConfirmCloudTransfer(activity, cs, push);
        }
        catch (Exception ex)
        {
            dlg.Dismiss();
            UiKit.ShowMessageModal(activity, "Steam Cloud Error", ex.Message);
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
            text += $"\n\nThe save on {target} is backed up first. You can get it back with Restore Backup.";
        }

        UiKit.ShowConfirmModal(
            activity,
            $"{(push ? "Push" : "Pull")} '{cs.FolderName}'?",
            text,
            risky ? "Replace Anyway" : push ? "Push to Cloud" : "Pull from Cloud",
            async () =>
            {
                if (!push && WarnIfGameIsOpen(activity)) return;
                var (dlg, _, msgTv, _) = UiKit.ShowProgressModal(activity, push ? "Pushing Save" : "Pulling Save", "Connecting to Steam Cloud...");
                try
                {
                    var prog = new Progress<string>(m => msgTv.Text = m);
                    if (push) await SteamCloudSyncService.PushSaveToCloudAsync(cs, prog);
                    else await SteamCloudSyncService.PullSaveFromCloudAsync(cs, prog);
                }
                catch (Exception ex)
                {
                    dlg.Dismiss();
                    UiKit.ShowMessageModal(activity, push ? "Cloud Push Error" : "Cloud Pull Error", ex.Message);
                    return;
                }

                // The transfer is done. A failure to reload the list must not look like a failed sync.
                try { _cloudSlots = await SteamCloudSyncService.InspectCloudSavesAsync(); }
                catch { _cloudSlots = null; }
                dlg.Dismiss();
                activity.ShowToast(push ? $"Pushed '{cs.FolderName}' to Steam Cloud." : $"Pulled '{cs.FolderName}' from Steam Cloud.");
                activity.RefreshCurrentTab();
            },
            danger: risky);
    }

    /// <summary>A running game would write its own copy over a save that was just replaced.</summary>
    private static bool WarnIfGameIsOpen(MainActivity activity)
    {
        var manager = (Android.App.ActivityManager?)activity.GetSystemService(Android.Content.Context.ActivityService);
        if (manager?.RunningAppProcesses?.Any(p => p.ProcessName == $"{activity.PackageName}:game") != true) return false;
        UiKit.ShowMessageModal(activity, "Close Stardew Valley First",
            "The game is still open and could write over the save you are replacing. Quit it, then try again.");
        return true;
    }

    private static void PromptRestoreBackup(MainActivity activity)
    {
        var backups = SaveManagerService.ListBackups();
        if (backups.Count == 0)
        {
            activity.ShowToast("No save backups found yet.");
            return;
        }
        var opts = backups.Select(b => new ActionMenuOption(
            b.FileName,
            $"{b.SizeBytes / 1024} KB  •  {b.CreatedAt:MMM d, yyyy HH:mm}",
            () => ConfirmRestoreBackup(activity, b))).ToList();

        UiKit.ShowActionMenu(activity, "Restore Save Backup", "Select a backup archive to extract into /ValleyDuo/desktop/Saves", opts);
    }

    private static async void ConfirmRestoreBackup(MainActivity activity, SaveBackupInfo backup)
    {
        if (WarnIfGameIsOpen(activity)) return;
        RestorePreview preview;
        try { preview = await SaveManagerService.PreviewRestoreAsync(backup.FilePath); }
        catch (Exception ex)
        {
            UiKit.ShowMessageModal(activity, "Can't Read Backup", ex.Message);
            return;
        }

        var added = preview.Slots.Except(preview.Replaces).ToList();
        var text = $"Backup from {backup.CreatedAt:MMM d, yyyy HH:mm}.";
        if (preview.Replaces.Count > 0)
            text += $"\n\nReplaces your current save:\n{string.Join("\n", preview.Replaces)}\n\nWhat you have now is backed up first, so you can undo this.";
        if (added.Count > 0)
            text += $"\n\nAdds:\n{string.Join("\n", added)}";

        UiKit.ShowConfirmModal(activity, "Restore This Backup?", text, "Restore", async () =>
        {
            if (WarnIfGameIsOpen(activity)) return;
            var (dlg, _, _, _) = UiKit.ShowProgressModal(activity, "Restoring Backup", "Backing up current saves, then restoring...");
            try
            {
                var result = await SaveManagerService.RestoreBackupAsync(backup.FilePath);
                dlg.Dismiss();
                activity.RefreshCurrentTab();
                if (result.Skipped.Count > 0)
                    UiKit.ShowMessageModal(activity, "Backup Partly Restored",
                        $"Restored:\n{string.Join("\n", result.Restored)}\n\nSkipped, because the copy in the backup is incomplete:\n{string.Join("\n", result.Skipped)}");
                else
                    activity.ShowToast("Backup restored.");
            }
            catch (Exception ex)
            {
                dlg.Dismiss();
                UiKit.ShowMessageModal(activity, "Restore Failed", ex.Message);
            }
        }, danger: preview.Replaces.Count > 0);
    }

    private static void BuildLogsSection(MainActivity activity, ValleyTheme theme, LinearLayout root)
    {
        var summary = LogService.ReadLatestLog(1200);

        var bar = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
        var bLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        bLp.BottomMargin = UiKit.Dp(activity, 10);
        bar.LayoutParameters = bLp;

        bar.AddView(UiKit.PrimaryButton(activity, theme, "Upload to smapi.io", async () =>
        {
            var (dlg, _, _, _) = UiKit.ShowProgressModal(activity, "SMAPI Log", "Uploading SMAPI-latest.txt to smapi.io/log...");
            try
            {
                var url = await LogService.UploadToSmapiIoAsync();
                dlg.Dismiss();
                activity.CopyToClipboard("SMAPI Log URL", url);
                UiKit.ShowModal(
                    activity,
                    "SMAPI Log Uploaded",
                    "Link copied to clipboard",
                    (body, _) =>
                    {
                        var tv = UiKit.BodyText(activity, theme, url, 13.5f);
                        tv.SetTextColor(theme.Parse(theme.Primary));
                        body.AddView(tv);
                    },
                    new[]
                    {
                        new ModalAction("Done", () => { }),
                        new ModalAction("Open in Browser", () => activity.OpenExternalUrl(url), Primary: true)
                    });
            }
            catch (Exception ex)
            {
                dlg.Dismiss();
                UiKit.ShowMessageModal(activity, "Upload Failed", ex.Message);
            }
        }));

        var shareBtn = UiKit.SecondaryButton(activity, theme, "Share File", () => activity.ShareLatestSmapiLog());
        var sLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent);
        sLp.LeftMargin = UiKit.Dp(activity, 8);
        shareBtn.LayoutParameters = sLp;
        bar.AddView(shareBtn);
        root.AddView(bar);

        AddCrashCard(activity, theme, root);

        // Focus-aware Filter Chips
        var chipRow = UiKit.GridRow(activity, bottomMarginDp: 8);

        foreach (var (id, label) in new[]
        {
            ("simple", "Simple"),
            ("all", "Full log"),
            ("errors", "Error lines"),
            ("warnings", "Warning lines")
        })
        {
            bool sel = _logFilter == id;
            var fk = $"log:filter_{id}";
            var chip = sel
                ? UiKit.PrimaryButton(activity, theme, label, () => { _logFilter = id; activity.RefreshCurrentTab(preserveState: true, explicitFocusKey: fk); }, focusKey: fk)
                : UiKit.SecondaryButton(activity, theme, label, () => { _logFilter = id; activity.RefreshCurrentTab(preserveState: true, explicitFocusKey: fk); }, focusKey: fk);
            chip.TextSize = 11.5f;
            chip.SetMinimumHeight(UiKit.Dp(activity, 34));
            chip.SetPadding(UiKit.Dp(activity, 12), UiKit.Dp(activity, 6), UiKit.Dp(activity, 12), UiKit.Dp(activity, 6));
            var plp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent);
            plp.RightMargin = UiKit.Dp(activity, 8);
            chip.LayoutParameters = plp;
            chipRow.AddView(chip);
        }
        root.AddView(chipRow);

        var logCard = UiKit.Card(activity, theme, 12);
        if (!summary.Exists)
        {
            logCard.AddView(UiKit.BodyText(activity, theme, "No SMAPI-latest.txt log exists yet. Launch Stardew Valley once to generate a log.", 13f));
            root.AddView(logCard);
            UiKit.AnimateRiseUp(logCard, 0);
            return;
        }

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
        var pill = UiKit.Pill(activity, p.Count > 1 ? $"{label} ×{p.Count}" : label, Color.Argb(36, accent.R, accent.G, accent.B), accent);
        head.AddView(pill);

        var titleTv = UiKit.TitleText(activity, theme, title, 14.5f);
        var tLp = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f);
        tLp.LeftMargin = UiKit.Dp(activity, 10);
        tLp.RightMargin = UiKit.Dp(activity, 10);
        titleTv.LayoutParameters = tLp;
        head.AddView(titleTv);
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
                activity.ShowToast("Copied!");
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
