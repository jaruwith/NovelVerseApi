using NovelVerse.Domain.Enums;

namespace NovelVerse.Application.Features.Identity.Responses;

public sealed record LegalAcceptanceResponse(Guid UserId, UserStatus Status, IReadOnlyCollection<Guid> AcceptedDocumentIds);
