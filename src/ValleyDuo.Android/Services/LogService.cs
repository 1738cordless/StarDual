using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace ValleyDuo.Services;

public enum SmapiLogLevel
{
    Trace,
    Debug,
    Info,
    Alert,
    Warn,
    Error
}

public sealed class SmapiLogEntry
{
    public string Timestamp { get; set; } = "";
    public SmapiLogLevel Level { get; set; } = SmapiLogLevel.Info;
    public string Source { get; set; } = "";
    public string Message { get; set; } = "";
    public string RawLine { get; set; } = "";
}

public sealed class SmapiLogSummary
{
    public bool Exists { get; set; }
    public int ErrorCount { get; set; }
    public int WarningCount { get; set; }
    public int TotalLines { get; set; }
    public DateTime? LastModified { get; set; }
    public List<SmapiLogEntry> Entries { get; set; } = new();
}

public static class LogService
{
    private static readonly Regex LineRegex = new(
        @"^\[(\d{2}:\d{2}:\d{2})\s+(TRACE|DEBUG|INFO|ALERT|WARN|ERROR)\s+([^\]]+)\]\s*(.*)$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex UpdateLineRegex = new(
        @"^\s*(.+?)\s+([0-9][0-9a-zA-Z.\-+]*)\s*:\s*(https?://\S+)",
        RegexOptions.Compiled);

    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(30) };

    public static SmapiLogSummary ReadLatestLog(int maxEntries = 2500)
    {
        var summary = new SmapiLogSummary();
        if (!File.Exists(AppPaths.SmapiLatestLog)) return summary;

        summary.Exists = true;
        summary.LastModified = File.GetLastWriteTime(AppPaths.SmapiLatestLog);

        try
        {
            using var fs = new FileStream(AppPaths.SmapiLatestLog, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var sr = new StreamReader(fs);
            var lines = new List<string>();
            string? line;
            while ((line = sr.ReadLine()) != null)
                lines.Add(line);

            summary.TotalLines = lines.Count;
            int start = Math.Max(0, lines.Count - maxEntries);

            for (int i = start; i < lines.Count; i++)
            {
                var raw = lines[i];
                var m = LineRegex.Match(raw);
                if (m.Success)
                {
                    var lvl = ParseLevel(m.Groups[2].Value);
                    if (lvl == SmapiLogLevel.Error) summary.ErrorCount++;
                    else if (lvl == SmapiLogLevel.Warn) summary.WarningCount++;

                    summary.Entries.Add(new SmapiLogEntry
                    {
                        Timestamp = m.Groups[1].Value,
                        Level = lvl,
                        Source = m.Groups[3].Value.Trim(),
                        Message = m.Groups[4].Value,
                        RawLine = raw
                    });
                }
                else if (summary.Entries.Count > 0)
                {
                    summary.Entries[^1].Message += "\n" + raw;
                    summary.Entries[^1].RawLine += "\n" + raw;
                }
                else
                {
                    summary.Entries.Add(new SmapiLogEntry { Message = raw, RawLine = raw });
                }
            }
        }
        catch { }

        return summary;
    }

    /// <summary>
    /// Extracts SMAPI's own "You can update N mods" section from SMAPI-latest.txt.
    /// Zero 4-hour API cooldown, matching Cinderbox 0.8's instant update detection!
    /// </summary>
    public static Dictionary<string, (string Version, string Url)> ParseModUpdatesFromLatestLog()
    {
        var updates = new Dictionary<string, (string Version, string Url)>(StringComparer.OrdinalIgnoreCase);
        if (!File.Exists(AppPaths.SmapiLatestLog)) return updates;

        try
        {
            bool inUpdateBlock = false;
            foreach (var raw in File.ReadLines(AppPaths.SmapiLatestLog))
            {
                if (raw.Contains("You can update", StringComparison.OrdinalIgnoreCase) && raw.Contains("mod", StringComparison.OrdinalIgnoreCase))
                {
                    inUpdateBlock = true;
                    continue;
                }

                if (!inUpdateBlock) continue;

                var m = LineRegex.Match(raw);
                var body = m.Success ? m.Groups[4].Value : raw;
                if (string.IsNullOrWhiteSpace(body))
                {
                    inUpdateBlock = false;
                    continue;
                }

                var um = UpdateLineRegex.Match(body);
                if (um.Success)
                {
                    var modName = um.Groups[1].Value.Trim();
                    var ver = um.Groups[2].Value.Trim();
                    var url = um.Groups[3].Value.Trim();
                    updates[modName] = (ver, url);
                }
                else if (m.Success && !body.StartsWith("   "))
                {
                    inUpdateBlock = false;
                }
            }
        }
        catch { }

        return updates;
    }

    /// <summary>Uploads SMAPI-latest.txt to smapi.io/log and returns the shareable URL.</summary>
    public static async Task<string> UploadToSmapiIoAsync(CancellationToken ct = default)
    {
        if (!File.Exists(AppPaths.SmapiLatestLog))
            throw new FileNotFoundException("No SMAPI log found yet. Launch the game once to generate a log.");

        var logText = await File.ReadAllTextAsync(AppPaths.SmapiLatestLog, ct);
        var content = new FormUrlEncodedContent(new[]
        {
            new KeyValuePair<string, string>("input", logText)
        });

        using var resp = await Http.PostAsync("https://smapi.io/log", content, ct);
        var finalUrl = resp.RequestMessage?.RequestUri?.ToString();
        if (!string.IsNullOrWhiteSpace(finalUrl) && finalUrl.Contains("smapi.io/log/", StringComparison.OrdinalIgnoreCase))
            return finalUrl;

        var html = await resp.Content.ReadAsStringAsync(ct);
        var m = Regex.Match(html, @"https://smapi\.io/log/[a-f0-9]+", RegexOptions.IgnoreCase);
        if (m.Success) return m.Value;

        throw new Exception("Could not retrieve shareable link from smapi.io/log.");
    }

    private static SmapiLogLevel ParseLevel(string s) => s.ToUpperInvariant() switch
    {
        "TRACE" => SmapiLogLevel.Trace,
        "DEBUG" => SmapiLogLevel.Debug,
        "ALERT" => SmapiLogLevel.Alert,
        "WARN" => SmapiLogLevel.Warn,
        "ERROR" => SmapiLogLevel.Error,
        _ => SmapiLogLevel.Info
    };
}
