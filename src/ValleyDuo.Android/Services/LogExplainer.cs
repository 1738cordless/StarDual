using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace ValleyDuo.Services;

public enum LogProblemSeverity { Notice, Warning, Error }

/// <summary>One problem from the log, in words a player can act on.</summary>
public sealed class LogProblem
{
    public LogProblemSeverity Severity { get; init; }
    public string Title { get; init; } = "";
    public string Meaning { get; init; } = "";
    public string Fix { get; init; } = "";
    /// <summary>False when no rule matched, so the text is only a general description.</summary>
    public bool Recognized { get; init; } = true;
    public int Count { get; set; } = 1;
    public string RawText { get; init; } = "";
}

/// <summary>
/// Turns SMAPI log entries into plain explanations. Works only from what the log says:
/// anything it doesn't recognize is labelled as such instead of guessed at.
/// </summary>
public static class LogExplainer
{
    private const RegexOptions Opt = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Singleline;

    private static readonly Regex SkippedMod = new(@"^\s*-\s+(?<mod>.+?)\s+because\s+(?<why>.+)$", Opt);
    private static readonly Regex ListItem = new(@"^\s*-\s+(?<mod>.+?)\s*$", Opt);
    private static readonly Regex EventFailure = new(@"^(?:This mod|The mod) failed in the (?<event>[\w.]+) event", Opt);
    private static readonly Regex MissingFile = new(@"Could not find (?:a part of the path|file) '(?<path>[^']+)'", Opt);

    private enum Section { None, Skipped, SaveSerializer, Broken, Unstable, Ignored }

    public static List<LogProblem> Explain(IEnumerable<SmapiLogEntry> entries)
    {
        var found = new List<LogProblem>();
        var byKey = new Dictionary<string, LogProblem>(StringComparer.OrdinalIgnoreCase);
        var section = Section.None;
        bool inList = false;

        foreach (var e in entries)
        {
            bool isProblem = e.Level is SmapiLogLevel.Warn or SmapiLogLevel.Error;
            var text = e.Message.Trim();
            bool fromSmapi = e.Source.Equals("SMAPI", StringComparison.OrdinalIgnoreCase);

            if (fromSmapi && SectionFor(text) is { } next)
            {
                section = next;
                inList = false;
                continue;
            }
            if (!isProblem)
            {
                if (text.Length > 0) section = Section.None;
                continue;
            }
            if (text.Length == 0 || text.Trim('-', '=', ' ').Length == 0) continue;

            LogProblem? p;
            if (fromSmapi && section != Section.None)
            {
                if (text.StartsWith('-'))
                {
                    inList = true;
                    p = ExplainListItem(section, text, e);
                }
                else if (!inList || text.StartsWith('('))
                {
                    // Before the list this is SMAPI's introduction to it. In the list, brackets hold extra detail.
                    continue;
                }
                else
                {
                    section = Section.None;
                    p = ExplainMessage(text, e);
                }
            }
            else
            {
                p = ExplainMessage(text, e);
            }
            if (p == null) continue;

            var key = $"{p.Severity}|{p.Title}|{(p.Recognized ? p.Meaning : text)}";
            if (byKey.TryGetValue(key, out var same)) same.Count++;
            else
            {
                byKey[key] = p;
                found.Add(p);
            }
        }

        // OrderBy is stable, so problems of equal weight stay in the order they happened.
        return found.OrderByDescending(p => p.Severity).ToList();
    }

    /// <summary>Short status such as "2 errors • 1 warning", or an empty string when there is nothing to say.</summary>
    public static string CountText(int errors, int warnings)
    {
        var parts = new List<string>();
        if (errors > 0) parts.Add(errors == 1 ? "1 error" : $"{errors} errors");
        if (warnings > 0) parts.Add(warnings == 1 ? "1 warning" : $"{warnings} warnings");
        return string.Join("  •  ", parts);
    }

    private static Section? SectionFor(string text) => text.ToLowerInvariant() switch
    {
        "skipped mods" => Section.Skipped,
        "patched game code without harmony fix" => Section.Unstable,
        "changed save serializer" => Section.SaveSerializer,
        "broken mods" => Section.Broken,
        "patched game code" or "direct console access" or "direct system access" or "no update keys" or "bypassed safety checks" => Section.Ignored,
        _ => null
    };

    private static LogProblem? ExplainListItem(Section section, string text, SmapiLogEntry e)
    {
        if (section == Section.Skipped)
        {
            var m = SkippedMod.Match(text);
            return m.Success ? ExplainSkipped(m.Groups["mod"].Value, m.Groups["why"].Value.Trim(), e) : ExplainMessage(text, e);
        }

        var mod = ListItem.Match(text).Groups["mod"].Value;
        return section switch
        {
            Section.SaveSerializer => New(e, $"{mod} changes how saves are stored",
                "This isn't a fault. The mod adds its own data to your save file, so the save may not open if you remove the mod later.",
                "Back up your save before you remove this mod.", LogProblemSeverity.Notice),
            Section.Broken => New(e, $"{mod} is outdated but was loaded anyway",
                "SMAPI found code in this mod that doesn't match your game version, so parts of it may fail.",
                "Update the mod. If there is no update, turn it off."),
            Section.Unstable => New(e, $"{mod} may crash the game",
                "This mod changes the game's own code, and the SMAPI option that makes that safe is turned off.",
                "Turn the FixHarmony option back on in SMAPI's settings."),
            _ => null
        };
    }

    private static LogProblem ExplainSkipped(string mod, string why, SmapiLogEntry e)
    {
        var title = $"{mod} didn't load";
        Match m;

        if ((m = Regex.Match(why, @"(?:requires|needs) mods which aren't installed\s*\((?<ids>.+)\)", Opt)).Success)
            return New(e, title, $"It needs other mods that you don't have: {m.Groups["ids"].Value}.",
                "Install the mods named above, then start the game again.");
        if ((m = Regex.Match(why, @"needs the '(?<dep>.+?)' mod,? which couldn't be loaded", Opt)).Success)
            return New(e, title, $"It depends on {m.Groups["dep"].Value}, and that mod didn't load either.",
                $"Fix {m.Groups["dep"].Value} first. This one should then load too.");
        if ((m = Regex.Match(why, @"needs newer versions of some mods:\s*(?<ids>.+)$", Opt)).Success)
            return New(e, title, $"A mod it depends on is too old: {m.Groups["ids"].Value.TrimEnd('.')}.",
                "Update the mods named above.");
        if (Regex.IsMatch(why, @"no longer compatible|isn't compatible|not compatible", Opt))
            return New(e, title, "This version of the mod doesn't work with your version of the game or SMAPI.",
                "Look for a newer version of the mod. If there isn't one, turn it off.");
        if (Regex.IsMatch(why, @"64-bit mode", Opt))
            return New(e, title, "This is an old mod made for 32-bit versions of the game, so it can't run here.",
                "Look for a newer version of the mod.");
        if (Regex.IsMatch(why, @"XNB", Opt))
            return New(e, title, "This is an old kind of mod that replaces the game's own files. SMAPI can't load it.",
                "Look for a newer version that uses Content Patcher.");
        if (Regex.IsMatch(why, @"^initiali[sz]ation failed", Opt))
            return New(e, title, "The mod hit an error while it was being set up.",
                "Update the mod. If there is no update, turn it off.");
        if (Regex.IsMatch(why, @"needs SMAPI \S+", Opt))
            return New(e, title, "The mod was made for a newer version of SMAPI than the one in this app.",
                "Check for a Valley Duo update, or use an older version of the mod.");
        if (Regex.IsMatch(why, @"needs (?:Stardew Valley|game version) \S+", Opt))
            return New(e, title, "The mod was made for a newer version of Stardew Valley than yours.",
                "Update your game files, or use an older version of the mod.");
        if (Regex.IsMatch(why, @"multiple copies of this mod", Opt))
            return New(e, title, "The same mod is installed more than once, so SMAPI can't tell which copy to use.",
                "Delete the extra copies and keep the newest one.");
        if (Regex.IsMatch(why, @"obsolete", Opt))
            return New(e, title, "This mod isn't needed any more. The game or another mod now does the same job.",
                "You can remove it.");
        if (Regex.IsMatch(why, @"circular", Opt))
            return New(e, title, "This mod and another one each wait for the other to load first, so neither can start.",
                "Update both mods. If that doesn't help, turn one off.");
        if (Regex.IsMatch(why, @"manifest|empty folder|no files", Opt))
            return New(e, title, "The mod's folder is incomplete or damaged, so SMAPI can't read what the mod is.",
                "Delete the mod and install it again.");
        if (Regex.IsMatch(why, @"\bDLL\b|\.dll", Opt))
            return New(e, title, "The mod's main program file is missing, damaged or can't run on this device.",
                "Install the mod again. If it still fails, the mod may not support Android.");

        return New(e, title, $"SMAPI skipped it and gave this reason: {FirstLine(why).TrimEnd('.')}.",
            "Check the mod's page for an update.", recognized: false);
    }

    /// <summary>Explains the exception that stopped the game from starting, as saved in last-crash.txt.</summary>
    public static LogProblem ExplainCrash(string crashText)
    {
        var e = new SmapiLogEntry { Level = SmapiLogLevel.Error, Source = "game", Message = crashText, RawLine = crashText };
        if (Regex.IsMatch(crashText, @"Stardew Valley files were not found|Could not load Stardew Valley\.dll", Opt))
            return New(e, "The game files are missing",
                "Valley Duo couldn't find Stardew Valley on this device, so there was nothing to start.",
                "Download or import the game files again in setup.");
        if (Regex.Match(crashText, @"Your game files are Stardew Valley (?<v>[\d.]+), but mods need (?<need>[\d.]+\d)", Opt) is { Success: true } old)
            return New(e, "Your game is too old for mods",
                $"Your game files are Stardew Valley {old.Groups["v"].Value}, but mods need {old.Groups["need"].Value} or later.",
                "Download the game again from the \"public\" branch in Valley Duo's Steam settings, or copy newer game files from your PC.");
        if (Regex.IsMatch(crashText, @"Stardew Valley\.dll is damaged", Opt))
            return New(e, "A game file is damaged",
                "The main Stardew Valley file couldn't be read. This happens when a download or copy was cut short.",
                "Download or import the game files again in setup.");
        if (Regex.IsMatch(crashText, @"Could not load StardewModdingAPI\.dll|SmapiAndroidLauncher", Opt)
            && Regex.IsMatch(crashText, @"Root Error: System\.(?:IO\.FileNotFound|Missing\w+)Exception", Opt))
            return New(e, "The mod loader is missing or damaged",
                "SMAPI is the part that loads your mods. Valley Duo couldn't start it.",
                "Run setup again to put SMAPI back.");

        if (Regex.IsMatch(crashText, @"^The game closed by itself: out of memory", Opt | RegexOptions.Multiline))
            return New(e, "Android closed the game to free memory",
                "The device ran out of memory. This mostly happens when another app is open on top of the game. The farm is as it was when you last slept.",
                "Turn on \"Stay awake\" in Settings, and close other apps before you play. Large mods, like ones with many pictures, use the most memory.");
        if (Regex.IsMatch(crashText, @"^The game closed by itself: stopped answering", Opt | RegexOptions.Multiline))
            return New(e, "The game froze and was closed",
                "The game didn't answer for a while, so Android offered to close it. The farm is as it was when you last slept.",
                "If it happens again at the same moment, turn off the mod you added last.");

        var p = ExplainMessage(crashText, e);
        if (p is { Recognized: true }) return p;
        if (Regex.IsMatch(crashText, @"^The game closed by itself: crashed", Opt | RegexOptions.Multiline))
            return New(e, "The game crashed while it was running",
                "Something went wrong in the game or in one of your mods. The farm is as it was when you last slept.",
                "If it happens again, turn off the mod you added last, or try \"Play without mods\".", recognized: false);
        return New(e, "The game couldn't start",
            "Something failed before the game opened. Valley Duo doesn't have an explanation for this one yet.",
            "Try again with mods turned off. If that works, one of your mods is the cause.", recognized: false);
    }

    /// <summary>Returns null for lines that only repeat or introduce another line.</summary>
    private static LogProblem? ExplainMessage(string text, SmapiLogEntry e)
    {
        var who = string.IsNullOrWhiteSpace(e.Source) ? "The game" : e.Source;
        if (who.Equals("game", StringComparison.OrdinalIgnoreCase)) who = "The game";
        bool isMod = who != "The game" && who != "SMAPI";
        Match m;

        if (who == "SMAPI")
        {
            // "Failed:" repeats in the skipped mods list, and the others are follow-ups to the line before them.
            if (Regex.IsMatch(text, @"^Failed: |^Malicious mod (?:file )?detected|^This file has been flagged as malicious|^You should immediately delete|^If you ask for help, make sure|^You can update to |^- ", Opt))
                return null;
            if ((m = Regex.Match(text, @"^The '(?<mod>.+?)' mod has been flagged as a malicious mod", Opt)).Success)
                return New(e, $"{m.Groups["mod"].Value} may be harmful",
                    "SMAPI has this mod on its list of dangerous mods, so it stopped the game from starting.",
                    "Delete this mod now and don't install it again.");
            if ((m = Regex.Match(text, @"^File path: '(?<path>.+)'", Opt)).Success)
                return New(e, "A harmful file is in your mods folder",
                    $"SMAPI has \"{FileName(m.Groups["path"].Value)}\" on its list of dangerous files, so it stopped the game from starting.",
                    "Delete the mod that contains this file, and don't install it again.");
            if (Regex.IsMatch(text, @"^The game crashed last time you played", Opt))
                return New(e, "The game crashed last time you played",
                    "This is about the session before this one. This time the game got past that point.",
                    "If it keeps crashing, turn off the mod you added last.", LogProblemSeverity.Warning);
            if (Regex.IsMatch(text, @"^A new version of SMAPI was detected", Opt))
                return New(e, "A newer version of SMAPI is out",
                    "SMAPI comes with Valley Duo, so you don't need to install it yourself.",
                    "Check for a Valley Duo update.", LogProblemSeverity.Notice);
            if (Regex.IsMatch(text, @"^Detected mod files directly inside", Opt))
                return New(e, "Some mod files are in the wrong place",
                    "They are loose in the Mods folder, so SMAPI ignored them. Each mod needs its own folder.",
                    "Delete the loose files and install that mod again.");
            if (Regex.IsMatch(text, @"content files were modified or corrupted", Opt))
                return New(e, "Some of the game's own files were changed",
                    "They no longer match the original game, often because an old mod replaced them. This can cause crashes or missing art.",
                    "Download the game files again.");
            if (Regex.IsMatch(text, @"content file (?:doesn't exist|could not be loaded)", Opt))
                return New(e, "Some of the game's own files are missing or damaged",
                    "SMAPI couldn't read the list it uses to check the game's files.",
                    "Download the game files again.");
            if ((m = Regex.Match(text, @"^(?<mod>.+?) uses deprecated code", Opt)).Success)
                return New(e, $"{m.Groups["mod"].Value} will need an update",
                    "It works for now, but it relies on something that a future version of SMAPI will remove.",
                    "Update the mod when a new version comes out.", LogProblemSeverity.Notice);
            if (Regex.IsMatch(text, @"^You disabled (?:update checks|mod blacklist updates|content integrity checks)", Opt))
                return New(e, "One of SMAPI's checks is turned off",
                    "SMAPI won't warn you about updates, unsafe mods or damaged game files, depending on which check is off.",
                    "Nothing to fix if you turned it off on purpose.", LogProblemSeverity.Notice);
            if (Regex.IsMatch(text, @"menu crashed while drawing itself", Opt))
                return New(e, "A menu had to be closed",
                    "The menu hit an error while it was being drawn, so SMAPI closed it to keep the game running.",
                    "If the same menu keeps closing, update or turn off mods that change it.");
            if (Regex.IsMatch(text, @"mod-provided API|per-mod API|provides an API instance|provides a per-mod API", Opt))
                return New(e, "Two mods couldn't work together",
                    "One mod tried to use features from another and couldn't. Both may still work on their own.",
                    "Update the mods named in the details.");
            if (Regex.IsMatch(text, @"isn't compatible with Stardew Valley", Opt))
                return New(e, "The game couldn't use this device's graphics",
                    "It asked for a graphics feature it couldn't get.",
                    "Restart the device and try again.");
            if (Regex.IsMatch(text, @"^Main thread task .+ took ", Opt))
                return New(e, "The game paused for a moment",
                    "One step took longer than usual, which you may have seen as a short freeze.",
                    "Nothing to fix unless it happens often.", LogProblemSeverity.Notice);
            if (Regex.IsMatch(text, @"^SMAPI shutting down", Opt))
                return null;
        }
        if (Regex.IsMatch(text, @"couldn't load some (?:core )?translation", Opt))
            return New(e, $"{who} has a problem with its translations",
                "Some of its text may be missing or show in English.",
                isMod ? $"Update {who}." : "Run setup again if text is missing.");
        if (isMod && Regex.IsMatch(text, @"^- .+\.json", Opt))
            return null; // the file list under the translation warning above
        if (Regex.IsMatch(text, @"took \S+ms, which exceeds the", Opt))
            return New(e, $"{who} is slowing the game down",
                "One of the things this mod does takes long enough that you may notice stutter.",
                $"Update {who}, or turn it off if the game feels slow.", LogProblemSeverity.Notice);

        // Specific causes come first, because the same cause can sit inside any of the general failures below.
        if (Regex.IsMatch(text, @"OutOfMemoryException|out of memory", Opt))
            return New(e, "The device ran out of memory",
                "The game and its mods needed more memory than was free, which can cause missing art or a crash.",
                "Close other apps. If it keeps happening, turn off large art or map mods.");
        if (Regex.IsMatch(text, @"No space left on device|Disk full", Opt))
            return New(e, "Your storage is full",
                "The game couldn't write a file because there is no free space. A save made now may fail.",
                "Free up some storage before you keep playing.");
        if (Regex.IsMatch(text, @"UnauthorizedAccessException|Permission denied|Access to the path .+ is denied", Opt))
            return New(e, $"{who} wasn't allowed to use a file",
                "Android blocked access to a file that was needed.",
                "Check that Valley Duo has permission to manage files in Android settings.");
        if (Regex.IsMatch(text, @"couldn't check for (?:a )?(?:new|updated?)|failed to check for updates?|error checking for updates?", Opt))
            return New(e, "Couldn't check for updates",
                "SMAPI couldn't reach the internet to look for new versions. Your game isn't affected.",
                "Nothing to fix. It will try again next time.", LogProblemSeverity.Notice);
        if (Regex.IsMatch(text, @"Steam achievements? won't work|Galaxy achievements? won't work|achievements? .+ (?:isn't|not) loaded", Opt))
            return New(e, "Store achievements are off",
                "The Steam or GOG app isn't running with the game, so achievements there won't unlock.",
                "Nothing to fix. This is normal on Android.", LogProblemSeverity.Notice);
        if (Regex.IsMatch(text, @"MissingMethodException|MissingFieldException|MissingMemberException|TypeLoadException|Method not found:|Field not found:|Could not load type", Opt))
            return New(e, $"{who} doesn't match your game version",
                "It tried to use something that doesn't exist in this version of the game, SMAPI or another mod.",
                isMod ? $"Update {who}. If there is no update, turn it off." : "Update your mods, then try again.");
        if (Regex.IsMatch(text, @"DllNotFoundException|BadImageFormatException|Unable to load shared library", Opt))
            return New(e, $"{who} needs something Android doesn't have",
                "It tried to use a program file that isn't available here, often one made only for PCs.",
                isMod ? $"Look for an Android version of {who}, or turn it off." : "Turn off the mod you added last and try again.");
        if (Regex.IsMatch(text, @"HarmonyException|Failed to patch|Harmony patch(?:es)? .*fail|Patching exception", Opt))
            return New(e, $"{who} couldn't change part of the game",
                "It tries to alter the game's own code, and that change didn't work. Some of its features may be missing.",
                isMod ? $"Update {who}." : "Update your mods.");
        if ((m = MissingFile.Match(text)).Success)
            return New(e, $"{who} is missing a file",
                $"It looked for \"{FileName(m.Groups["path"].Value)}\" and couldn't find it.",
                isMod ? $"Install {who} again." : "If this names a mod's file, install that mod again.");
        if (Regex.IsMatch(text, @"JsonReaderException|JsonSerializationException|(?:invalid|can't parse|couldn't parse|failed parsing) .*JSON|isn't valid JSON", Opt))
            return New(e, $"{who} couldn't read a settings file",
                "One of its files has a typing mistake or is damaged.",
                isMod ? $"If you edited a file for {who}, undo that. Otherwise install the mod again." : "Install the mod named in the log again.");

        if (Regex.IsMatch(text, @"crashed on entry", Opt))
            return New(e, $"{who} crashed while starting",
                "The mod hit an error as it loaded, so some or all of it won't work.",
                $"Update {who}. If it still crashes, turn it off.");
        if ((m = EventFailure.Match(text)).Success)
            return New(e, $"{who} hit an error {When(m.Groups["event"].Value)}",
                "SMAPI stopped the error from closing the game, but something this mod does may not have worked.",
                $"Update {who}. If you notice problems in the game, turn it off.");
        if (Regex.IsMatch(text, @"crashed when (?:loading|editing) asset|incorrectly set asset|propagating changes to asset", Opt))
            return New(e, $"{who} couldn't change some game content",
                "The mod failed while adding or editing art, text or a map, so that part may look unchanged.",
                isMod ? $"Update {who}." : "Update the mod named in the log.");
        if (who.Equals("Content Patcher", StringComparison.OrdinalIgnoreCase))
            return New(e, "A content pack has a change that didn't apply",
                "Content Patcher skipped or couldn't finish one change from a content pack, so some art, text or maps may look unchanged.",
                "Update the content pack named in the details, and the mods it needs.");
        if (Regex.IsMatch(text, @"ContentLoadException|(?:failed|couldn't|could not) load(?:ing)? (?:asset|image|texture|map|tilesheet)|invalid tilesheet", Opt))
            return New(e, "Some game content couldn't be loaded",
                "A picture, map or data file is missing or damaged. You may see missing art or an area that won't open.",
                "Reinstall the mod that adds it. If you use no mods, download the game files again.");
        if (Regex.IsMatch(text, @"error occurred in the (?:base update|overridden update|game's draw) loop|^Critical app domain exception|recover game draw state", Opt))
            return New(e, "The game itself hit an error",
                "Something went wrong in the main game. SMAPI tries to carry on, but the game may freeze or close.",
                "If it keeps happening, turn off the mod you added last and try again.");
        if (Regex.IsMatch(text, @"The game failed to launch|SMAPI failed to initialize", Opt))
            return New(e, "The game couldn't start",
                "Something failed while the game was opening.",
                "Try again with mods turned off. If that works, one of your mods is the cause.");
        if (Regex.IsMatch(text, @"NullReferenceException|Object reference not set", Opt))
            return New(e, $"{who} hit an error",
                "It expected something to be there and it wasn't. This is a mistake in the code and not something you did.",
                isMod ? $"Update {who}. If you notice problems in the game, turn it off." : "If it keeps happening, turn off the mod you added last.");

        var kind = e.Level == SmapiLogLevel.Error ? "an error" : "a warning";
        return New(e, $"{who} reported {kind}",
            $"Valley Duo doesn't have an explanation for this one yet. The log says: \"{FirstLine(text)}\"",
            isMod ? $"If something isn't working, update {who} first." : "If something isn't working, share the log to get help.",
            recognized: false);
    }

    private static LogProblem New(SmapiLogEntry e, string title, string meaning, string fix,
        LogProblemSeverity? severity = null, bool recognized = true) => new()
    {
        Severity = severity ?? (e.Level == SmapiLogLevel.Error ? LogProblemSeverity.Error : LogProblemSeverity.Warning),
        Title = title,
        Meaning = meaning,
        Fix = fix,
        Recognized = recognized,
        RawText = e.RawLine
    };

    private static string When(string evt) => evt[(evt.LastIndexOf('.') + 1)..].ToLowerInvariant() switch
    {
        "gamelaunched" => "as the game started",
        "saveloaded" or "loadstagechanged" => "as your save loaded",
        "saving" or "saved" or "savecreating" or "savecreated" => "while saving",
        "daystarted" => "at the start of a day",
        "dayending" => "at the end of a day",
        "assetrequested" or "assetready" or "assetsinvalidated" => "while loading game content",
        "menuchanged" => "when a menu opened or closed",
        "warped" => "when you changed area",
        "rendering" or "rendered" or "renderingworld" or "renderedworld" or "renderinghud" or "renderedhud"
            or "renderingactivemenu" or "renderedactivemenu" or "renderingstep" or "renderedstep" => "while drawing the screen",
        "buttonpressed" or "buttonreleased" or "buttonschanged" or "cursormoved" or "mousewheelscrolled" => "when you pressed a control",
        _ => "while the game was running"
    };

    private static string FileName(string path) => path[(path.LastIndexOfAny(new[] { '/', '\\' }) + 1)..];

    private static string FirstLine(string text)
    {
        var line = text.Split('\n')[0].Trim();
        return line.Length > 180 ? line[..180] + "..." : line;
    }
}
