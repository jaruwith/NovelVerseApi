namespace NovelVerse.Application.Features.Story;

public static class StoryRules
{
    public const int MaxTitleLength = 200;
    public const int MaxSynopsisLength = 5000;
    public const int MaxCategories = 3;
    public const int MaxTags = 10;
    public const int MaxTagLength = 50;

    public static readonly IReadOnlySet<string> SupportedLanguages =
        new HashSet<string>(StringComparer.Ordinal) { "th", "en" };
}
