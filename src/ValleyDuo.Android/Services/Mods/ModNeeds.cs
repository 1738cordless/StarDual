using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace ValleyDuo.Services.Mods;

public enum NeedState { Ready, Missing, TurnedOff, TooOld, Elsewhere }

/// <summary>One other mod that a mod asks for, and what the player has to do about it.</summary>
/// <param name="Note">What the mod's author wrote about it, if that says anything useful.</param>
public sealed record ModNeed(string Name, NeedState State, bool Optional = false, string Note = "", int? NexusModId = null,
    string Url = "", string MinimumVersion = "", InstalledModInfo? Installed = null)
{
    /// <summary>Whether the mod won't work until the player does something.</summary>
    public bool Blocks => !Optional && State != NeedState.Ready;

    public string Explanation => State switch
    {
        NeedState.Ready => "You have it",
        NeedState.TurnedOff => "You have it, but it's turned off",
        NeedState.TooOld => $"Yours is too old. It has to be {MinimumVersion} or newer",
        NeedState.Elsewhere => "Not on Nexus Mods, so it can't be added from here",
        _ => "You don't have it yet"
    };

    /// <summary>The one word for what picking it does. Empty when there is nothing to do.</summary>
    public string Action => State switch
    {
        NeedState.Missing => "Get",
        NeedState.TurnedOff => "Turn on",
        NeedState.TooOld => "Update",
        NeedState.Elsewhere => "Website",
        _ => ""
    };
}

/// <summary>Works out what else a mod needs, and says it in plain words.</summary>
public static class ModNeeds
{
    // Authors have no separate place to mark an optional mod, so they write it in the note.
    private static readonly Regex OptionalNote = new(@"\b(optional(ly)?|recommended|not (strictly )?(required|needed|necessary))\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex NotOptionalNote = new(@"\b(not optional|required|mandatory|necessary|must)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    // These only repeat what the list already says.
    private static readonly Regex EmptyNote = new(@"^\W*(hard |soft )?(required|requirement|mandatory|necessary|needed|must have|dependency|optional|recommended)\W*$", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static bool IsOptional(string note)
    {
        if (!OptionalNote.IsMatch(note)) return false;
        return Regex.IsMatch(note, @"\bnot (strictly )?(required|needed|necessary)\b", RegexOptions.IgnoreCase) || !NotOptionalNote.IsMatch(note);
    }

    /// <summary>For a mod that isn't installed, from the list on its Nexus page.</summary>
    public static List<ModNeed> FromNexus(IEnumerable<NexusRequirement> requirements, IReadOnlyList<InstalledModInfo> installed)
        => Sort(requirements.Select(r =>
        {
            var copies = installed.Where(m => r.ModId != null && m.NexusModId == r.ModId).ToList();
            if (copies.Count == 0) copies = installed.Where(m => Plain(m.Name) == Plain(r.Name)).ToList();
            var have = copies.FirstOrDefault(m => m.IsEnabled) ?? copies.FirstOrDefault();
            var state = have != null ? (have.IsEnabled ? NeedState.Ready : NeedState.TurnedOff)
                : r.ModId == null ? NeedState.Elsewhere : NeedState.Missing;
            return new ModNeed(r.Name, state, IsOptional(r.Notes), UsefulNote(r.Notes), r.ModId, r.Url, "", have);
        }));

    /// <summary>For an installed mod, from its own files, which are more exact than the Nexus page.</summary>
    public static List<ModNeed> FromInstalled(InstalledModInfo mod, IReadOnlyList<NexusRequirement> onNexus, IReadOnlyList<InstalledModInfo> installed)
        => Sort(mod.Requirements.Select(r =>
        {
            // The files name mods by an internal ID, so the Nexus page's list says where to get them.
            var page = onNexus.FirstOrDefault(n => r.NexusModId != null && n.ModId == r.NexusModId || Plain(n.Name) == Plain(r.Name));
            var copies = installed.Where(m => m.UniqueId.Equals(r.UniqueId, StringComparison.OrdinalIgnoreCase)).ToList();
            return new ModNeed(r.Name, r.State switch
            {
                RequirementState.Missing => NeedState.Missing,
                RequirementState.TurnedOff => NeedState.TurnedOff,
                RequirementState.TooOld => NeedState.TooOld,
                _ => NeedState.Ready
            }, false, UsefulNote(page?.Notes ?? ""), r.NexusModId ?? page?.ModId, page?.Url ?? "", r.MinimumVersion ?? "",
                copies.FirstOrDefault(m => m.IsEnabled) ?? copies.FirstOrDefault());
        }));

    private static List<ModNeed> Sort(IEnumerable<ModNeed> needs)
        => needs.OrderBy(n => n.Optional).ThenBy(n => n.State == NeedState.Ready).ToList();

    private static string UsefulNote(string note) => EmptyNote.IsMatch(note) ? "" : note.Trim();

    private static string Plain(string s) => new(s.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());

    /// <summary>What's left to do, in one line.</summary>
    public static string Headline(IReadOnlyList<ModNeed> needs)
    {
        var todo = needs.Where(n => n.Blocks).ToList();
        if (todo.Count == 0) return needs.Any(n => !n.Optional) ? "You have everything it needs" : "No other mods needed";
        string verb = todo.All(n => n.State == NeedState.TurnedOff) ? "Turn on" : todo.All(n => n.State == NeedState.TooOld) ? "Update" : "Get";
        if (todo.Count == 1) return $"{verb} {todo[0].Name} first";
        return todo.Select(n => n.State).Distinct().Count() == 1 || verb == "Get" && todo.All(n => n.State is NeedState.Missing or NeedState.Elsewhere)
            ? $"{verb} {todo.Count} other mods first"
            : $"{todo.Count} other mods need your attention first";
    }
}
