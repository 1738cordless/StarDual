using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using ValleyDuo.Services;
using ValleyDuo.Services.Mods;

namespace ValleyDuo.UI;

/// <summary>
/// Downloads mods from Nexus and installs them. Premium accounts download straight away. Nexus makes free
/// accounts confirm each file on its website, whose "Mod manager download" button then opens Valley Duo again.
/// </summary>
public static class ModDownloads
{
    private static readonly Dictionary<int, string> Running = new();

    /// <summary>Whether a mod is being downloaded or installed. Starting the game now could load it half installed.</summary>
    public static bool IsBusy => Running.Count > 0;

    /// <summary>What to show on the mod's button while it downloads, or null when it isn't downloading.</summary>
    public static string? ProgressOf(int modId) => Running.GetValueOrDefault(modId);

    public static async void Choose(ModsView page, int modId, string name)
    {
        var activity = page.Activity;
        var key = ConfigManager.Current.NexusApiKey;
        if (string.IsNullOrWhiteSpace(key)) { page.PromptNexusKey(); return; }
        try
        {
            var files = await ModManagerService.FetchNexusModFilesAsync(modId, key);
            if (files.Count == 0) { activity.ShowToast("This mod has no files to download right now."); return; }
            var main = files.Where(f => f.CategoryName.Equals("MAIN", StringComparison.OrdinalIgnoreCase)).ToList();
            if (files.Count == 1 || main.Count == 1 && files.Count == main.Count) { await StartAsync(activity, modId, name, files[0], null); return; }

            UiKit.ShowActionMenu(activity, name, "This mod has more than one file", files.Select(f => new ActionMenuOption(
                f.Name,
                $"{(f.CategoryName.Equals("MAIN", StringComparison.OrdinalIgnoreCase) ? "Main file" : "Optional extra")}   v{f.Version}   {f.SizeKb / 1024.0:0.0} MB",
                async () => await StartAsync(activity, modId, name, f, null),
                Highlight: f.IsPrimary)).ToList());
        }
        catch (Exception ex) { activity.ShowToast($"Couldn't list this mod's files: {ex.Message}"); }
    }

    /// <summary>Carries on after the player confirmed a download on the Nexus website.</summary>
    public static async Task ContinueFromWebsiteAsync(MainActivity activity, NxmLink link)
    {
        var key = ConfigManager.Current.NexusApiKey;
        if (string.IsNullOrWhiteSpace(key)) { activity.ShowToast("Connect Nexus in the mods page first, then press the download button again."); return; }
        try
        {
            var file = (await ModManagerService.FetchNexusModFilesAsync(link.ModId, key)).FirstOrDefault(f => f.FileId == link.FileId)
                ?? new NexusModFileInfo { FileId = link.FileId, FileName = $"mod-{link.ModId}.zip", Name = "Mod" };
            await StartAsync(activity, link.ModId, file.Name, file, link);
        }
        catch (Exception ex) { activity.ShowToast($"Download failed: {ex.Message}"); }
    }

    private static async Task StartAsync(MainActivity activity, int modId, string name, NexusModFileInfo file, NxmLink? link)
    {
        if (Running.ContainsKey(modId)) return;
        void Report(string? text)
        {
            if (text == null) Running.Remove(modId); else Running[modId] = text;
            activity.ModDownloadChanged();
        }
        try
        {
            Report("Starting download...");
            var url = await ModManagerService.GetNexusDownloadLinkAsync(modId, file.FileId, ConfigManager.Current.NexusApiKey, link);
            if (string.IsNullOrWhiteSpace(url))
            {
                Report(null);
                if (link != null) { activity.ShowToast("Nexus says that download link has expired. Press the button on the website again."); return; }
                activity.ShowToast("On the Nexus page, press Slow download. Valley Duo will do the rest.");
                activity.OpenExternalUrl($"https://www.nexusmods.com/stardewvalley/mods/{modId}?tab=files&file_id={file.FileId}&nmm=1");
                return;
            }
            var progress = new Progress<string>(text =>
            {
                if (!Running.ContainsKey(modId)) return;
                int percent = text.LastIndexOf(' ') is var at and > 0 && text.EndsWith('%') ? at : -1;
                Report(percent > 0 ? $"Downloading {text[(percent + 1)..]}" : "Installing...");
            });
            var done = await ModManagerService.DownloadAndInstallFromUrlAsync(url, file.FileName, progress);
            Report(null);
            activity.RefreshCurrentTab(preserveState: true);
            if (done.Notes.Count > 0) UiKit.ShowMessageModal(activity, $"{name} is installed", string.Join("\n\n", done.Notes));
            else activity.ShowToast($"{name} is installed.");
        }
        catch (Exception ex)
        {
            Report(null);
            activity.ShowToast($"Couldn't install {name}: {ex.Message}");
        }
    }
}
