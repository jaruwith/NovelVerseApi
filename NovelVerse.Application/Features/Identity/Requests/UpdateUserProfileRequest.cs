namespace NovelVerse.Application.Features.Identity.Requests;

public sealed record UpdateUserProfileRequest(string DisplayName, string CreatorSlug);
