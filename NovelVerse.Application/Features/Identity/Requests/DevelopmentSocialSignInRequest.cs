using NovelVerse.Domain.Enums;

namespace NovelVerse.Application.Features.Identity.Requests;

public sealed record DevelopmentSocialSignInRequest(
    SocialProvider Provider,
    string ProviderSubject,
    string Email,
    string DisplayName);
