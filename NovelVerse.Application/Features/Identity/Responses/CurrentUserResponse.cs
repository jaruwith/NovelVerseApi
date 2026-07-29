using NovelVerse.Domain.Enums;

namespace NovelVerse.Application.Features.Identity.Responses;

public sealed record CurrentUserResponse(
    Guid Id,
    UserStatus Status,
    string DisplayName,
    string? CreatorSlug,
    DateTimeOffset? ActivatedAt,
    DateTimeOffset CreatedAt,
    UserRole Role);
