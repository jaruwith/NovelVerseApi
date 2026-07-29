using NovelVerse.Application.Common.Exceptions;

namespace NovelVerse.Application.Features.VideoContent.Services;

public static class YouTubeUrlParser
{
    public static string ExtractVideoId(string? input)
    {
        if (string.IsNullOrWhiteSpace(input) || !Uri.TryCreate(input.Trim(), UriKind.Absolute, out var uri) ||
            uri.Scheme != Uri.UriSchemeHttps)
            throw Invalid();

        string? id = null;
        var host = uri.IdnHost.ToLowerInvariant();
        if (host == "youtu.be" && uri.Segments.Length == 2)
            id = uri.AbsolutePath.Trim('/');
        else if ((host == "youtube.com" || host == "www.youtube.com") &&
                 uri.AbsolutePath.Equals("/watch", StringComparison.OrdinalIgnoreCase))
        {
            var query = ParseQuery(uri.Query);
            if (!query.ContainsKey("list")) id = query.GetValueOrDefault("v");
        }

        if (string.IsNullOrWhiteSpace(id) || id.Length != 11 ||
            id.Any(c => !(char.IsAsciiLetterOrDigit(c) || c is '-' or '_')))
            throw Invalid();
        return id;
    }

    private static Dictionary<string, string> ParseQuery(string query)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var part in query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var pair = part.Split('=', 2);
            if (pair.Length == 2)
                result.TryAdd(Uri.UnescapeDataString(pair[0]), Uri.UnescapeDataString(pair[1]));
        }
        return result;
    }

    private static ValidationException Invalid() => new("Video URL is invalid.",
        new Dictionary<string, string[]> { ["url"] = [
            "Use a YouTube video URL in youtu.be/{id} or youtube.com/watch?v={id} format."
        ] });
}
