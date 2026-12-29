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
    /// <summary>Every problem in the whole log in plain words, worst first. The counts above come from this list.</summary>
    public List<LogProblem> Problems { get; set; } = new();
}

public static class LogService
{
    private static readonly Regex LineRegex = new(
        @"^\[(\d{2}:\d{2}:\d{2})\s+(TRACE|DEBUG|INFO|ALERT|WARN|ERROR)\s+([^\]]+)\]\s*(.*)$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly object CacheLock = new();
    private static (DateTime Modified, long Length, List<SmapiLogEntry> Entries, List<LogProblem> Problems, int Lines)? _cache;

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
            lock (CacheLock)
            {
                var info = new FileInfo(AppPaths.SmapiLatestLog);
                if (_cache is not { } c || c.Modified != info.LastWriteTimeUtc || c.Length != info.Length)
                {
                    var entries = ParseEntries(out int lineCount);
                    c = (info.LastWriteTimeUtc, info.Length, entries, LogExplainer.Explain(entries), lineCount);
                    _cache = c;
                }

                summary.TotalLines = c.Lines;
                summary.Entries = c.Entries.Skip(Math.Max(0, c.Entries.Count - maxEntries)).ToList();
                summary.Problems = c.Problems;
                summary.ErrorCount = c.Problems.Count(p => p.Severity == LogProblemSeverity.Error);
                summary.WarningCount = c.Problems.Count(p => p.Severity == LogProblemSeverity.Warning);
            }
        }
        catch { }

        return summary;
    }

    private static List<SmapiLogEntry> ParseEntries(out int lineCount)
    {
        var entries = new List<SmapiLogEntry>();
        var text = new StringBuilder();
        lineCount = 0;

        // Joins the lines of a multi-line message once, because adding them one by one is slow for long stack traces.
        void Finish()
        {
            if (entries.Count == 0) return;
            var e = entries[^1];
            e.RawLine = text.ToString();
            int extra = e.RawLine.IndexOf('\n');
            if (extra >= 0) e.Message += e.RawLine[extra..];
        }

        using var fs = new FileStream(AppPaths.SmapiLatestLog, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var sr = new StreamReader(fs);
        while (sr.ReadLine() is { } raw)
        {
            lineCount++;
            if (TryParseLine(raw, out var next) || entries.Count == 0)
            {
                Finish();
                text.Clear().Append(raw);
                entries.Add(next ?? new SmapiLogEntry { Message = raw });
            }
            else
            {
                text.Append('\n').Append(raw);
            }
        }
        Finish();
        return entries;
    }

    /// <summary>
    /// Reads "[17:02:44 ERROR Mod Name] message". Done by hand because the log can be tens of thousands of lines,
    /// and because mod names can hold brackets themselves, such as "[CP] East Scarp".
    /// </summary>
    private static bool TryParseLine(string raw, out SmapiLogEntry? entry)
    {
        entry = null;
        if (raw.Length < 12 || raw[0] != '[' || raw[3] != ':' || raw[6] != ':' || raw[9] != ' ') return false;

        int levelEnd = raw.IndexOf(' ', 10);
        if (levelEnd < 0 || ParseLevel(raw[10..levelEnd]) is not { } level) return false;

        int depth = 1, close = levelEnd;
        while (++close < raw.Length)
        {
            if (raw[close] == '[') depth++;
            else if (raw[close] == ']' && --depth == 0) break;
        }
        if (close >= raw.Length) return false;

        var source = raw[levelEnd..close].Trim();
        if (source.StartsWith("screen_", StringComparison.Ordinal) && source.IndexOf(' ') is > 0 and var gap)
            source = source[(gap + 1)..].TrimStart();

        entry = new SmapiLogEntry
        {
            Timestamp = raw[1..9],
            Level = level,
            Source = source,
            Message = raw[(close + 1)..].TrimStart()
        };
        return true;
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

    private static SmapiLogLevel? ParseLevel(string s) => s switch
    {
        "TRACE" => SmapiLogLevel.Trace,
        "DEBUG" => SmapiLogLevel.Debug,
        "ALERT" => SmapiLogLevel.Alert,
        "WARN" => SmapiLogLevel.Warn,
        "ERROR" or "CRITICAL" => SmapiLogLevel.Error,
        "INFO" or "SUCCESS" => SmapiLogLevel.Info,
        _ => null
    };
}
