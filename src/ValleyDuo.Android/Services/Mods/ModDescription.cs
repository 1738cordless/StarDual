using System;
using System.Collections.Generic;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace ValleyDuo.Services.Mods;

public enum DescriptionBlockKind { Text, Image, Divider }

/// <summary>One piece of a mod's description. Content is simple HTML for text and a web address for images.</summary>
public sealed record DescriptionBlock(DescriptionBlockKind Kind, string Content = "");

/// <summary>
/// Turns the BBCode that Nexus Mods stores into blocks the preview can draw. Every word of the
/// description is kept. Only author-picked fonts and colours are dropped, since they are often unreadable on dark themes.
/// </summary>
public static class ModDescription
{
    private static readonly Regex TagRegex = new(
        @"\[(?<close>/)?(?<name>\*|/?b|i|u|s|size|color|font|url|img|list|quote|code|center|left|right|justify|heading|line|spoiler|youtube|email)(?:=(?<arg>[^\]]*))?\]",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static List<DescriptionBlock> Parse(string? source)
    {
        var blocks = new List<DescriptionBlock>();
        if (string.IsNullOrWhiteSpace(source)) return blocks;

        var text = Regex.Replace(source, @"<br\s*/?>(\r?\n)?", "\n", RegexOptions.IgnoreCase);
        text = Regex.Replace(WebUtility.HtmlDecode(text), "[\uFEFF\u200B]", "").Replace("\r\n", "\n").Replace('\r', '\n');

        var html = new StringBuilder();
        var open = new List<(string Name, string Start, string End)>();
        var lists = new Stack<int>(); // -1 for bullets, otherwise the last number used
        int pos = 0;

        void Flush()
        {
            for (int i = open.Count - 1; i >= 0; i--) html.Append(open[i].End);
            var content = TrimBreaks(html.ToString());
            if (WebUtility.HtmlDecode(Regex.Replace(content, "<[^>]+>", "")).Trim().Length > 0)
                blocks.Add(new DescriptionBlock(DescriptionBlockKind.Text, content));
            html.Clear();
            foreach (var tag in open) html.Append(tag.Start);
        }

        void Close(string name)
        {
            int at = open.FindLastIndex(t => t.Name == name);
            if (at < 0) return;
            for (int i = open.Count - 1; i >= at; i--) html.Append(open[i].End);
            open.RemoveAt(at);
            for (int i = at; i < open.Count; i++) html.Append(open[i].Start);
        }

        void Open(string name, string start, string end)
        {
            open.Add((name, start, end));
            html.Append(start);
        }

        foreach (Match m in TagRegex.Matches(text))
        {
            if (m.Index < pos) continue;
            AppendText(html, text[pos..m.Index]);
            pos = m.Index + m.Length;

            var name = m.Groups["name"].Value.ToLowerInvariant();
            var arg = m.Groups["arg"].Value.Trim().Trim('"', '\'');
            bool closing = m.Groups["close"].Success;

            switch (name)
            {
                case "b" or "i" or "u" or "s":
                    var tag = name == "s" ? "strike" : name;
                    if (closing) Close(name); else Open(name, $"<{tag}>", $"</{tag}>");
                    break;

                case "heading":
                    if (closing) Close(name); else Open(name, "<b><big>", "</big></b>");
                    break;

                case "size":
                    if (closing) Close(name);
                    else if (int.TryParse(arg, out int size) && size >= 4) Open(name, "<big>", "</big>");
                    else if (size == 1) Open(name, "<small>", "</small>");
                    else Open(name, "", "");
                    break;

                case "code":
                    if (closing) Close(name); else Open(name, "<tt>", "</tt>");
                    break;

                case "quote":
                    Break(html);
                    if (closing) Close(name); else Open(name, "<i>", "</i>");
                    break;

                case "url" or "email":
                    if (closing) { Close(name); break; }
                    var target = arg;
                    if (target.Length == 0)
                    {
                        int end = text.IndexOf($"[/{name}]", pos, StringComparison.OrdinalIgnoreCase);
                        if (end > pos) target = text[pos..end].Trim();
                    }
                    if (name == "url" && Uri.TryCreate(target, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https")
                        Open(name, $"<a href=\"{WebUtility.HtmlEncode(uri.AbsoluteUri)}\">", "</a>");
                    else
                        Open(name, "", "");
                    break;

                case "img" or "youtube" when !closing:
                {
                    int end = text.IndexOf($"[/{name}]", pos, StringComparison.OrdinalIgnoreCase);
                    if (end < 0) break;
                    var content = text[pos..end].Trim();
                    pos = end + name.Length + 3;
                    if (name == "youtube")
                    {
                        var link = Regex.IsMatch(content, @"^[\w-]{6,20}$") ? "https://www.youtube.com/watch?v=" + content : content;
                        html.Append($"<a href=\"{WebUtility.HtmlEncode(link)}\">Watch the video on YouTube</a>");
                    }
                    else if (Uri.TryCreate(content, UriKind.Absolute, out var img) && img.Scheme is "http" or "https")
                    {
                        Flush();
                        blocks.Add(new DescriptionBlock(DescriptionBlockKind.Image, img.AbsoluteUri));
                    }
                    break;
                }

                case "line" when !closing:
                    Flush();
                    blocks.Add(new DescriptionBlock(DescriptionBlockKind.Divider));
                    break;

                case "list":
                    if (closing) { if (lists.Count > 0) lists.Pop(); Break(html); }
                    else lists.Push(arg == "1" ? 0 : -1);
                    break;

                case "*" when !closing:
                {
                    Break(html);
                    int depth = Math.Max(0, lists.Count - 1);
                    for (int i = 0; i < depth; i++) html.Append("&nbsp;&nbsp;&nbsp;&nbsp;");
                    int number = lists.Count > 0 ? lists.Pop() : -1;
                    if (number >= 0) number++;
                    lists.Push(number);
                    html.Append(number > 0 ? $"{number}. " : "•&nbsp;");
                    break;
                }
            }
        }

        AppendText(html, text[pos..]);
        Flush();
        return blocks;
    }

    private static void AppendText(StringBuilder html, string text)
    {
        if (text.Length == 0) return;
        html.Append(WebUtility.HtmlEncode(text).Replace("  ", "&nbsp; ").Replace("\n", "<br>"));
    }

    private static void Break(StringBuilder html)
    {
        if (html.Length > 0 && !html.ToString(Math.Max(0, html.Length - 4), Math.Min(4, html.Length)).Equals("<br>"))
            html.Append("<br>");
    }

    private static string TrimBreaks(string html)
        => Regex.Replace(Regex.Replace(Regex.Replace(html, @"<a [^>]*>((?:\s|<br>)*)</a>", "$1"), @"^(\s|<br>)+", ""), @"(\s|<br>)+$", "");
}
