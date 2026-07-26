namespace NovelVerse.Api.Configuration;

public sealed class CorsOptions
{
    public const string SectionName = "Cors";
    public const string LocalFrontendPolicy = "LocalFrontend";

    public string[] AllowedOrigins { get; init; } = [];
}
