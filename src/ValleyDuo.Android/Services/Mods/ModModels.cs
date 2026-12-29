using System;
using System.Collections.Generic;
using ValleyDuo.Services.Mods;

namespace ValleyDuo.Services;

public sealed class InstalledModInfo
{
    public string FolderPath { get; set; } = "";
    public string FolderName { get; set; } = "";
    public string Name { get; set; } = "";
    public string Author { get; set; } = "";
    public string Version { get; set; } = "";
    public string Description { get; set; } = "";
    public string UniqueId { get; set; } = "";
    public string? ContentPackFor { get; set; }
    public bool IsEnabled { get; set; } = true;
    public bool IsCoreOrBundled { get; set; }
    public int? NexusModId { get; set; }
    public string? AvailableUpdateVersion { get; set; }
    public string? UpdateUrl { get; set; }
    public string? MinimumApiVersion { get; set; }
    public string? MinimumGameVersion { get; set; }
    public bool EntryDllMissing { get; set; }
    public List<ModDependency> Dependencies { get; set; } = new();
    /// <summary>Required mods that aren't installed, are turned off or are too old.</summary>
    public List<string> MissingDependencies { get; set; } = new();
    public List<ModRequirement> Requirements { get; } = new();
    /// <summary>Why this mod won't work with the current setup. Empty for a mod that should run.</summary>
    public List<ModProblem> Problems { get; } = new();
}

public sealed record ModDependency(string UniqueId, string? MinimumVersion, bool Required);

public sealed class NexusModSummary
{
    public int ModId { get; set; }
    public string Name { get; set; } = "";
    public string Summary { get; set; } = "";
    public string Author { get; set; } = "";
    public string Version { get; set; } = "";
    public string Category { get; set; } = "";
    public string PictureUrl { get; set; } = "";
    public string ThumbnailUrl { get; set; } = "";
    public long Endorsements { get; set; }
    public long Downloads { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }
    public List<NexusRequirement> Requirements { get; set; } = new();
    public string NexusUrl => $"https://www.nexusmods.com/stardewvalley/mods/{ModId}";
}
