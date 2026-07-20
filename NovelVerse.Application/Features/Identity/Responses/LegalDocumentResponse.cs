using NovelVerse.Domain.Enums;

namespace NovelVerse.Application.Features.Identity.Responses;

public sealed record LegalDocumentResponse(
    Guid Id,
    LegalDocumentType DocumentType,
    string Version,
    string Title,
    string Content,
    bool IsRequired,
    DateTimeOffset EffectiveAt);
