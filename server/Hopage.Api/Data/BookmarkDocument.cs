using Hopage.Api.Models;
using System.Net;
using System.Text.RegularExpressions;

namespace Hopage.Api.Data;

public sealed record BookmarkLink(string Title, string Url, string Folder);

public static class BookmarkDocument
{
    public static string Export(IReadOnlyList<ServiceItem> services)
    {
        var ungrouped = services
            .Where(service => string.IsNullOrWhiteSpace(service.Group))
            .OrderBy(service => service.Name, StringComparer.OrdinalIgnoreCase);
        var groups = services
            .Where(service => !string.IsNullOrWhiteSpace(service.Group))
            .GroupBy(service => service.Group)
            .OrderBy(group => group.Key, StringComparer.OrdinalIgnoreCase);

        using var writer = new StringWriter();
        writer.WriteLine("<!DOCTYPE NETSCAPE-Bookmark-file-1>");
        writer.WriteLine("<META HTTP-EQUIV=\"Content-Type\" CONTENT=\"text/html; charset=UTF-8\">");
        writer.WriteLine("<TITLE>Hopage Bookmarks</TITLE>");
        writer.WriteLine("<H1>Hopage Bookmarks</H1>");
        writer.WriteLine("<DL><p>");

        foreach (var service in ungrouped)
        {
            writer.WriteLine($"    <DT><A HREF=\"{Html(service.Url)}\">{Html(service.Name)}</A>");
        }

        foreach (var group in groups)
        {
            writer.WriteLine($"    <DT><H3>{Html(group.Key)}</H3>");
            writer.WriteLine("    <DL><p>");

            foreach (var service in group.OrderBy(service => service.Name, StringComparer.OrdinalIgnoreCase))
            {
                writer.WriteLine($"        <DT><A HREF=\"{Html(service.Url)}\">{Html(service.Name)}</A>");
            }

            writer.WriteLine("    </DL><p>");
        }

        writer.WriteLine("</DL><p>");
        return writer.ToString();
    }

    public static IReadOnlyList<BookmarkLink> Parse(string html, int maxLinks)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(maxLinks, 0);
        if (string.IsNullOrWhiteSpace(html))
        {
            return [];
        }

        var bookmarks = new List<BookmarkLink>();
        var folder = "";
        var match = Regex.Match(
            html,
            @"<DT>\s*(?:(?<folder><H3\b[^>]*>(?<folderText>.*?)</H3>)|(?<link><A\b(?<attrs>[^>]*)>(?<title>.*?)</A>))",
            RegexOptions.IgnoreCase |
            RegexOptions.Singleline |
            RegexOptions.CultureInvariant |
            RegexOptions.NonBacktracking);

        while (match.Success)
        {
            if (match.Groups["folder"].Success)
            {
                folder = CleanHtmlText(match.Groups["folderText"].Value);
                match = match.NextMatch();
                continue;
            }

            var hrefMatch = Regex.Match(
                match.Groups["attrs"].Value,
                @"\bHREF\s*=\s*(?:""(?<url>[^""]+)""|'(?<url>[^']+)'|(?<url>[^\s>]+))",
                RegexOptions.IgnoreCase |
                RegexOptions.CultureInvariant |
                RegexOptions.NonBacktracking);
            var url = WebUtility.HtmlDecode(hrefMatch.Groups["url"].Value).Trim();
            var title = CleanHtmlText(match.Groups["title"].Value);

            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
                (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) ||
                string.IsNullOrWhiteSpace(title))
            {
                match = match.NextMatch();
                continue;
            }

            if (bookmarks.Count >= maxLinks)
            {
                throw new ArgumentException(
                    $"Bookmark import contains more than {maxLinks} valid links.",
                    nameof(html));
            }

            bookmarks.Add(new BookmarkLink(title, url, folder));
            match = match.NextMatch();
        }

        return bookmarks;
    }

    public static string CreateIconText(string title)
    {
        var initials = title
            .Split(new[] { ' ', '-', '_', '.', '/' }, StringSplitOptions.RemoveEmptyEntries)
            .Where(part => char.IsLetterOrDigit(part[0]))
            .Select(part => char.ToUpperInvariant(part[0]))
            .Take(2)
            .ToArray();

        return initials.Length > 0 ? new string(initials) : "BK";
    }

    private static string CleanHtmlText(string value) =>
        WebUtility.HtmlDecode(Regex.Replace(
            value,
            "<.*?>",
            string.Empty,
            RegexOptions.Singleline | RegexOptions.NonBacktracking)).Trim();

    private static string Html(string value) => WebUtility.HtmlEncode(value);
}
