using System;
using System.Collections.Generic;
using System.Linq;
using Android.Graphics;
using Android.Views;
using Android.Widget;
using ValleyDuo.Services;

namespace ValleyDuo.UI;

/// <summary>The Saves page: the farms on this device, Steam Cloud, backups, and the game log.</summary>
public sealed class SavesAndLogsView : SectionPage
{
    private const int LogSection = 3;

    private static readonly Section[] Sections =
    {
        new("Farms", "Every farm on this device"),
        new("Steam Cloud", "Carry on with the same farm on your PC and Steam Deck"),
        new("Backups", "Copies to go back to"),
        new("Game log", "How your last game went")
    };

    private static int _open;
    private static string _logFilter = "simple"; // simple, all, errors, warnings
    private static List<CloudSaveSlotStatus>? _cloudSlots;

    public SavesAndLogsView(MainActivity activity, ValleyTheme theme) : base(activity, theme) => Start("Saves", Sections, _open);

    /// <summary>Which section the page opens on the next time it is shown.</summary>
    public static void OpenOn(bool log) => _open = log ? LogSection : _open == LogSection ? 0 : _open;

    protected override void Remember(int section) => _open = section;

    protected override void Fill(int section)
    {
        switch (section)
        {
            case 0: AddFarms(); break;
            case 1: AddCloud(); break;
            case 2: AddBackups(); break;
            default: AddLog(); break;
        }
    }

    // ==================== Cards ====================

    private TextView Line(string text, float sp, Color color, float topDp = 0)
    {
        var line = UiKit.BodyText(Activity, Theme, text, sp);
        line.SetTextColor(color);
        line.SetPadding(0, Dp(topDp), 0, 0);
        return line;
    }

    /// <summary>A glass card with its contents on the left and its buttons on the right, or below on a narrow screen.</summary>
    private LinearLayout ActionCard(View contents, params Button?[] buttons)
    {
        var card = UiKit.Card(Activity, Theme, 18);
        card.Orientation = Wide ? Orientation.Horizontal : Orientation.Vertical;
        if (Wide) card.SetGravity(GravityFlags.CenterVertical);
        ((LayoutParams)card.LayoutParameters!).BottomMargin = Dp(10);
        card.AddView(contents, Wide ? new LayoutParams(0, WrapContent, 1f) : new LayoutParams(MatchParent, WrapContent));

        var row = ButtonLine(buttons);
        if (row.ChildCount > 0)
            card.AddView(row, new LayoutParams(WrapContent, WrapContent) { LeftMargin = Dp(Wide ? 14 : 0), TopMargin = Dp(Wide ? 0 : 14) });
        return card;
    }

    private LinearLayout ButtonLine(params Button?[] buttons)
    {
        var row = new LinearLayout(Activity) { Orientation = Orientation.Horizontal, Focusable = false };
        row.SetClipChildren(false);
        foreach (var button in buttons)
        {
            if (button == null) continue;
            button.SetPadding(Dp(15), 0, Dp(15), 0);
            row.AddView(button, new LayoutParams(WrapContent, Dp(42)) { LeftMargin = row.ChildCount > 0 ? Dp(8) : 0 });
        }
        return row;
    }

    /// <summary>An icon, a large line and an explanation: for the main thing in a section, or for when it's empty.</summary>
    private View Message(UiIconKind icon, string title, string text, Color? iconColor = null)
    {
        var row = new LinearLayout(Activity) { Orientation = Orientation.Horizontal, Focusable = false };
        row.SetGravity(GravityFlags.CenterVertical);
        var picture = UiKit.Icon(Activity, icon, iconColor ?? Theme.Parse(Theme.TextPrimary));
        ((LayoutParams)picture.LayoutParameters!).RightMargin = Dp(18);
        row.AddView(picture);

        var lines = new LinearLayout(Activity) { Orientation = Orientation.Vertical };
        lines.AddView(UiKit.TitleText(Activity, Theme, title, 18f));
        lines.AddView(Line(text, 13f, Theme.Parse(Theme.TextSecondary), 3));
        row.AddView(lines, new LayoutParams(0, WrapContent, 1f));
        return row;
    }

    // ==================== Farms ====================

    private void AddFarms()
    {
        bool signedIn = SteamCloudSyncService.HasSavedSteamSession;
        var saves = SaveManagerService.ListSaves();
        if (saves.Count == 0)
        {
            Body.AddView(ActionCard(Message(UiIconKind.Sprout, "No farms yet", "Start one in the game, or download one from Steam Cloud.", Theme.Parse(Theme.Success))));
            return;
        }

        foreach (var save in saves)
        {
            var primary = Theme.Parse(Theme.TextPrimary);
            var secondary = Theme.Parse(Theme.TextSecondary);
            var text = new LinearLayout(Activity) { Orientation = Orientation.Vertical };
            text.AddView(UiKit.TitleText(Activity, Theme, save.FarmName, 20f));
            text.AddView(Line(save.FarmerName, 13.5f, secondary, 1));
            text.AddView(Line($"{save.Season} {save.Day}, year {save.Year}", 14f, primary, 9));
            var played = save.PlayTimeFormatted.Length > 0 ? $", {save.PlayTimeFormatted} played" : "";
            text.AddView(Line($"{save.Money:N0}g{played}\nSaved {save.LastModified:d MMM yyyy, HH:mm}", 12.5f, secondary, 3));

            var backUp = UiKit.SecondaryButton(Activity, Theme, "Back up", () => BackUpFarm(Activity, save), focusKey: $"sav:backup_{save.FolderName}");
            var upload = signedIn ? UiKit.SecondaryButton(Activity, Theme, "Upload", () => CheckThenConfirm(Activity, save.FolderName, push: true), focusKey: $"sav:upload_{save.FolderName}") : null;
            var card = ActionCard(text, backUp, upload);
            if (SeasonColor(save.Season) is { } season)
                card.Background = UiKit.RoundedBox(UiKit.WithAlpha(UiKit.BlendColors(primary, season, 0.7f), 0.11f), Dp(UiKit.Corner));
            if (Body.ChildCount <= 2) ShowsHeading(backUp, upload);
            Body.AddView(card);
        }
    }

    /// <summary>Focusing one of these scrolls all the way up, so the heading and the top of the first card show again.</summary>
    private static void ShowsHeading(params View?[] views)
    {
        foreach (var view in views)
            if (view != null) UiMotion.StopsAt(view, null);
    }

    private static Color? SeasonColor(string season) => season.ToLowerInvariant() switch
    {
        "spring" => Color.ParseColor("#86C97A"),
        "summer" => Color.ParseColor("#EBC15A"),
        "fall" => Color.ParseColor("#D98650"),
        "winter" => Color.ParseColor("#86B4E0"),
        _ => (Color?)null
    };

    // ==================== Steam Cloud ====================

    private void AddCloud()
    {
        if (!SteamCloudSyncService.HasSavedSteamSession)
        {
            Body.AddView(ActionCard(Message(UiIconKind.Cloud, "Not signed in", "Sign in to share farms with your PC and Steam Deck."),
                UiKit.PrimaryButton(Activity, Theme, "Sign in", () => Activity.OpenSteamSignInDialog(), focusKey: "sav:signin")));
            return;
        }

        var compare = UiKit.PrimaryButton(Activity, Theme, "Compare", () => CompareWithCloud(Activity), focusKey: "sav:compare");
        ShowsHeading(compare);
        Body.AddView(ActionCard(Message(UiIconKind.Cloud, "Compare with Steam Cloud", _cloudSlots is { Count: 0 }
            ? "There are no farms here or in Steam Cloud yet."
            : "Shows which farms are newer here or on your PC."), compare));

        if (_cloudSlots is { Count: > 0 })
        {
            var names = SaveManagerService.ListSaves().ToDictionary(s => s.FolderName, s => s.FarmName, StringComparer.Ordinal);
            foreach (var cs in _cloudSlots) Body.AddView(CloudCard(cs, names.GetValueOrDefault(cs.FolderName)));
        }
        Group("Steam account", Action(SteamAuthService.SignedInAccount, "Signed in on this device", "Switch", "sav:switch", () => Activity.OpenSteamSignInDialog()));
    }

    /// <param name="farmName">Null for a farm that isn't on this device, because only its folder name is known then.</param>
    private View CloudCard(CloudSaveSlotStatus cs, string? farmName)
    {
        var (state, color) = cs.State switch
        {
            CloudSyncState.InSync => ("The same here and in Steam Cloud", Theme.Success),
            CloudSyncState.CloudNewer => ("Newer in Steam Cloud", Theme.Warning),
            CloudSyncState.CloudOnly => ("Only in Steam Cloud", Theme.TextSecondary),
            CloudSyncState.LocalNewer => ("Newer on this device", Theme.Warning),
            CloudSyncState.LocalOnly => ("Only on this device", Theme.TextSecondary),
            CloudSyncState.Conflict => ("Changed in both places", Theme.Danger),
            _ => ("Couldn't compare", Theme.TextSecondary)
        };
        var text = new LinearLayout(Activity) { Orientation = Orientation.Vertical };
        text.AddView(UiKit.TitleText(Activity, Theme, farmName ?? cs.FolderName, 18f));
        // The questions before a transfer use the folder name, so it has to be on the card too.
        if (farmName != null) text.AddView(Line(cs.FolderName, 12.5f, Theme.Parse(Theme.TextSecondary)));
        text.AddView(Line(state, 13.5f, Theme.Parse(color), 4));

        var dates = new LinearLayout(Activity) { Orientation = Orientation.Horizontal };
        void AddDate(string place, DateTimeOffset? when)
        {
            var column = new LinearLayout(Activity) { Orientation = Orientation.Vertical };
            column.AddView(Line(place, 12f, Theme.Parse(Theme.TextSecondary)));
            column.AddView(Line(when is { } at ? $"{at.LocalDateTime:d MMM, HH:mm}" : "No save", 13f, Theme.Parse(Theme.TextPrimary)));
            dates.AddView(column, new LayoutParams(0, WrapContent, 1f));
        }
        AddDate("This device", cs.LocalTimestamp);
        AddDate("Steam Cloud", cs.CloudTimestamp);
        text.AddView(dates, new LayoutParams(MatchParent, WrapContent) { TopMargin = Dp(8) });

        return ActionCard(text,
            cs.CloudFiles.Count > 0 ? UiKit.SecondaryButton(Activity, Theme, "Download", () => CheckThenConfirm(Activity, cs.FolderName, push: false), focusKey: $"sav:pull_{cs.FolderName}") : null,
            cs.LocalTimestamp.HasValue ? UiKit.SecondaryButton(Activity, Theme, "Upload", () => CheckThenConfirm(Activity, cs.FolderName, push: true), focusKey: $"sav:push_{cs.FolderName}") : null);
    }

    // ==================== Backups ====================

    private void AddBackups()
    {
        var backups = SaveManagerService.ListBackups();
        if (SaveManagerService.ListSaves().Count > 0)
        {
            var backUp = UiKit.PrimaryButton(Activity, Theme, "Back up", () => BackUpAll(Activity), focusKey: "sav:backup_all");
            ShowsHeading(backUp);
            Body.AddView(ActionCard(Message(UiIconKind.Saves, "Back up every farm", "Keeps a copy on this device."), backUp));
        }
        Group(null,
            Action("Restore a backup", backups.Count == 0
                ? "There are no backups yet"
                : $"The latest is from {backups[0].CreatedAt:d MMM yyyy, HH:mm}. What you have now is backed up first.", "Choose", "sav:restore", () => PromptRestoreBackup(Activity)),
            AppPaths.HasCinderboxSaves ? Action("Import from Cinderbox", "Copies the farms you have there", "Import", "sav:import_cb", () => Activity.PromptImportCinderboxSavesOnly()) : null,
            Info("Where your farms are", AppPaths.Saves));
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

    // ==================== Game log ====================

    private void AddLog()
    {
        var summary = LogService.ReadLatestLog(1200);

        bool crashed = AddCrashCard();
        if (!summary.Exists)
        {
            Body.AddView(ActionCard(Message(UiIconKind.Log, "Nothing here yet", "The log appears after you play for the first time.")));
            return;
        }
        AddLogSummary(summary, crashed);

        Body.AddView(SettingRows.Choice(Activity, Theme,
            new[] { ("simple", "In plain words"), ("errors", "Errors"), ("warnings", "Warnings"), ("all", "Everything") }, _logFilter, "log:filter_", (id, key) =>
            {
                _logFilter = id;
                Activity.RefreshCurrentTab(preserveState: true, explicitFocusKey: key);
            }), new LayoutParams(MatchParent, WrapContent) { TopMargin = Dp(6), BottomMargin = Dp(12) });

        if (_logFilter == "simple") AddProblems(summary, crashed);
        else AddRawLog(summary);
    }

    /// <summary>How the last game went, and how to show the log to someone who can help.</summary>
    private void AddLogSummary(SmapiLogSummary summary, bool crashed)
    {
        var counts = LogExplainer.CountText(summary.ErrorCount, summary.WarningCount);
        bool fine = counts.Length == 0;
        var contents = new LinearLayout(Activity) { Orientation = Orientation.Vertical };
        contents.AddView(Message(fine && !crashed ? UiIconKind.Check : UiIconKind.Log, !fine ? counts : crashed ? "No other problems in the log" : "No problems found",
            $"From your last game on {summary.LastModified:d MMM, HH:mm}", fine && !crashed ? Theme.Parse(Theme.Success) : null));
        contents.AddView(Line("Need help? Upload the log to smapi.io to get a link you can send to someone, or share the file with another app.",
            13f, Theme.Parse(Theme.TextSecondary), 12));

        var upload = UiKit.SecondaryButton(Activity, Theme, "Upload the log", () => UploadLog(Activity, Theme), focusKey: "log:upload");
        var share = UiKit.SecondaryButton(Activity, Theme, "Share the file", () => Activity.ShareLatestSmapiLog(), focusKey: "log:share");
        ShowsHeading(upload, share);
        contents.AddView(ButtonLine(upload, share), new LayoutParams(WrapContent, WrapContent) { TopMargin = Dp(12) });
        Body.AddView(ActionCard(contents));
    }

    private void AddRawLog(SmapiLogSummary summary)
    {
        var entries = summary.Entries.Where(e => _logFilter switch
        {
            "errors" => e.Level == SmapiLogLevel.Error,
            "warnings" => e.Level == SmapiLogLevel.Warn || e.Level == SmapiLogLevel.Error,
            _ => true
        }).TakeLast(250).ToList();
        if (entries.Count == 0)
        {
            AddQuietLine(_logFilter switch
            {
                "errors" => "There are no errors in this log.",
                "warnings" => "There are no warnings in this log.",
                _ => "This log is empty."
            });
            return;
        }

        var logCard = UiKit.Card(Activity, Theme, 16);
        // Small text needs a calmer surface than clear glass, whatever the artwork behind it.
        logCard.Background = UiKit.RoundedBox(UiKit.WithAlpha(Theme.Parse(Theme.Surface), 0.6f), Dp(UiKit.Corner));
        foreach (var e in entries)
        {
            var line = Line(e.RawLine, 11f, e.Level switch
            {
                SmapiLogLevel.Error => Theme.Parse(Theme.Danger),
                SmapiLogLevel.Warn => Theme.Parse(Theme.Warning),
                SmapiLogLevel.Alert => Theme.Parse(Theme.Primary),
                SmapiLogLevel.Trace or SmapiLogLevel.Debug => Theme.Parse(Theme.TextSecondary),
                _ => UiKit.Glass(Theme, 0.85f)
            }, 3);
            line.SetTypeface(Typeface.Monospace, TypefaceStyle.Normal);
            logCard.AddView(line);
        }
        Body.AddView(logCard);
        UiKit.AnimateRiseUp(logCard, 0);
    }

    private void AddQuietLine(string text)
    {
        var line = UiKit.BodyText(Activity, Theme, text, 13.5f);
        line.SetPadding(Dp(16), Dp(4), Dp(16), 0);
        Body.AddView(line);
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

    private void AddProblems(SmapiLogSummary summary, bool crashed)
    {
        if (summary.Problems.Count == 0)
            AddQuietLine(summary.ErrorCount + summary.WarningCount == 0 
                ? crashed ? "The log has nothing more to say about it." : "There is nothing you need to do."
                : "Look under Errors and Warnings for the exact lines.");

        int index = 1;
        foreach (var p in summary.Problems.Take(MaxProblemCards))
        {
            var card = BuildProblemCard(p, null, $"log:problem_{index}");
            Body.AddView(card);
            UiKit.AnimateRiseUp(card, Math.Min(index++, 8));
        }

        int hidden = summary.Problems.Count - MaxProblemCards;
        if (hidden > 0) AddQuietLine($"{hidden} more in the full log.");
    }

    private LinearLayout BuildProblemCard(LogProblem p, DateTime? when, string focusKey, Button? extraButton = null)
    {
        var (label, color) = p.Severity switch
        {
            LogProblemSeverity.Error => ("Error", Theme.Danger),
            LogProblemSeverity.Warning => ("Warning", Theme.Warning),
            _ => ("Good to know", Theme.TextSecondary)
        };
        if (p.Count > 1) label += $", {p.Count} times";
        if (when is { } at) label += $", {at:d MMM, HH:mm}";

        var names = new LinearLayout(Activity) { Orientation = Orientation.Vertical };
        names.AddView(UiKit.TitleText(Activity, Theme, p.Title, 16f));
        names.AddView(Line(label, 12.5f, Theme.Parse(color), 1));

        var details = UiKit.SecondaryButton(Activity, Theme, "Details", () => ShowProblemDetails(Activity, Theme, p), focusKey: focusKey);
        var head = new LinearLayout(Activity) { Orientation = Orientation.Horizontal, Focusable = false };
        head.SetClipChildren(false);
        head.SetGravity(GravityFlags.CenterVertical);
        head.AddView(names, new LayoutParams(0, WrapContent, 1f) { RightMargin = Dp(12) });
        head.AddView(ButtonLine(details, extraButton));

        var contents = new LinearLayout(Activity) { Orientation = Orientation.Vertical };
        contents.SetClipChildren(false);
        contents.AddView(head);
        var meaning = Line(p.Meaning, 13f, Theme.Parse(Theme.TextSecondary), 10);
        meaning.SetLineSpacing(0f, 1.2f);
        contents.AddView(meaning);
        var fix = Line(p.Fix, 13.5f, Theme.Parse(Theme.TextPrimary), 6);
        fix.SetLineSpacing(0f, 1.2f);
        contents.AddView(fix);
        return ActionCard(contents);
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

    /// <summary>Shows last-crash.txt in plain words if the game failed to start or closed by itself.</summary>
    /// <returns>Whether there was a crash to show.</returns>
    private bool AddCrashCard()
    {
        var crashFile = System.IO.Path.Combine(AppPaths.Logs, "last-crash.txt");
        string crashText;
        DateTime when;
        try
        {
            if (!System.IO.File.Exists(crashFile)) return false;
            crashText = System.IO.File.ReadAllText(crashFile);
            when = System.IO.File.GetLastWriteTime(crashFile);
        }
        catch { return false; }
        if (string.IsNullOrWhiteSpace(crashText)) return false;

        var problem = LogExplainer.ExplainCrash(crashText);
        var clear = UiKit.SecondaryButton(Activity, Theme, "Clear", () =>
        {
            try { System.IO.File.Delete(crashFile); } catch { }
            Activity.RefreshCurrentTab();
        }, focusKey: "log:crash_clear");
        var card = BuildProblemCard(problem, when, "log:crash_details", clear);
        Body.AddView(card);
        UiKit.AnimateRiseUp(card, 0);
        return true;
    }
}
