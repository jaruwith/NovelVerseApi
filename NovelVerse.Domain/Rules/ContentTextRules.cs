using System.Text.RegularExpressions;

namespace NovelVerse.Domain.Rules;

public static partial class ContentTextRules
{
    public static bool ContainsHtmlMarkup(string value) =>
        HtmlTagPattern().IsMatch(value) || value.Contains("<!--", StringComparison.Ordinal);

    [GeneratedRegex(@"<\s*/?\s*[A-Za-z][^>]*>", RegexOptions.CultureInvariant)]
    private static partial Regex HtmlTagPattern();
}
