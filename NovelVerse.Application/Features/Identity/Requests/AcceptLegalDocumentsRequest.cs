using NovelVerse.Domain.Enums;

namespace NovelVerse.Application.Features.Identity.Requests;

public sealed record AcceptLegalDocumentsRequest(
    IReadOnlyCollection<Guid> LegalDocumentIds,
    AcceptanceSource AcceptanceSource);
