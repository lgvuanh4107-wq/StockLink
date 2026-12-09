using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Html;

namespace StockLink.Helpers
{
    /// <summary>
    /// Minimal, injection-safe Markdown renderer (bold, inline code, headings, bullet/numbered lists,
    /// tables, line breaks). All input is HTML-encoded BEFORE any markup is generated, so the
    /// output can never contain raw HTML from the model.
    /// </summary>
    public static class SafeMarkdown
    {
        private static readonly Regex Bold = new(@"\*\*(.+?)\*\*", RegexOptions.Compiled);
        private static readonly Regex Code = new(@"`([^`]+)`", RegexOptions.Compiled);
        private static readonly Regex Bullet = new(@"^\s*[-*•]\s+(.*)$", RegexOptions.Compiled);
        private static readonly Regex Numbered = new(@"^\s*\d+[.)]\s+(.*)$", RegexOptions.Compiled);
        private static readonly Regex Heading = new(@"^\s*#{1,6}\s+(.*)$", RegexOptions.Compiled);
        private static readonly Regex TableSep = new(@"^\s*\|?\s*:?-{2,}:?\s*(\|\s*:?-{2,}:?\s*)*\|?\s*$", RegexOptions.Compiled);

        private static string Inline(string text)
        {
            var enc = WebUtility.HtmlEncode(text);
            enc = Code.Replace(enc, "<code>$1</code>");
            enc = Bold.Replace(enc, "<strong>$1</strong>");
            return enc;
        }

        private static List<string> Cells(string line)
        {
            var s = line.Trim();
            if (s.StartsWith('|')) s = s[1..];
            if (s.EndsWith('|')) s = s[..^1];
            return s.Split('|').Select(c => c.Trim()).ToList();
        }

        public static IHtmlContent Render(string? markdown)
        {
            if (string.IsNullOrWhiteSpace(markdown)) return HtmlString.Empty;

            var lines = markdown.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            var sb = new StringBuilder();
            string? openList = null; // "ul" or "ol"

            void CloseList()
            {
                if (openList != null) { sb.Append("</").Append(openList).Append('>'); openList = null; }
            }

            for (var i = 0; i < lines.Length; i++)
            {
                var line = lines[i];

                if (string.IsNullOrWhiteSpace(line)) { CloseList(); continue; }

                // Table: header row followed by separator row
                if (line.Contains('|') && i + 1 < lines.Length && TableSep.IsMatch(lines[i + 1]) && lines[i + 1].Contains('-'))
                {
                    CloseList();
                    sb.Append("<div class=\"table-responsive\"><table class=\"table table-sm table-bordered align-middle\"><thead class=\"table-light\"><tr>");
                    foreach (var h in Cells(line)) sb.Append("<th>").Append(Inline(h)).Append("</th>");
                    sb.Append("</tr></thead><tbody>");
                    i += 2;
                    for (; i < lines.Length && lines[i].Contains('|') && !string.IsNullOrWhiteSpace(lines[i]); i++)
                    {
                        sb.Append("<tr>");
                        foreach (var c in Cells(lines[i])) sb.Append("<td>").Append(Inline(c)).Append("</td>");
                        sb.Append("</tr>");
                    }
                    i--;
                    sb.Append("</tbody></table></div>");
                    continue;
                }

                var m = Heading.Match(line);
                if (m.Success)
                {
                    CloseList();
                    sb.Append("<div class=\"fw-bold mt-2\">").Append(Inline(m.Groups[1].Value)).Append("</div>");
                    continue;
                }

                m = Bullet.Match(line);
                if (m.Success)
                {
                    if (openList != "ul") { CloseList(); sb.Append("<ul class=\"mb-2\">"); openList = "ul"; }
                    sb.Append("<li>").Append(Inline(m.Groups[1].Value)).Append("</li>");
                    continue;
                }

                m = Numbered.Match(line);
                if (m.Success)
                {
                    if (openList != "ol") { CloseList(); sb.Append("<ol class=\"mb-2\">"); openList = "ol"; }
                    sb.Append("<li>").Append(Inline(m.Groups[1].Value)).Append("</li>");
                    continue;
                }

                CloseList();
                sb.Append("<p class=\"mb-2\">").Append(Inline(line.Trim())).Append("</p>");
            }
            CloseList();

            return new HtmlString(sb.ToString());
        }
    }
}
