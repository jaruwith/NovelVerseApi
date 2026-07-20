using NovelVerse.Domain.Enums;

namespace NovelVerse.Domain.Entities;

public sealed class UserLegalAcceptance
{
    private UserLegalAcceptance() { DocumentVersion = string.Empty; }

    public UserLegalAcceptance(Guid id, Guid userId, Guid legalDocumentId, string documentVersion,
        DateTimeOffset acceptedAt, AcceptanceSource acceptanceSource)
    {
        Id = id;
        UserId = userId;
        LegalDocumentId = legalDocumentId;
        DocumentVersion = documentVersion;
        AcceptedAt = acceptedAt;
        AcceptanceSource = acceptanceSource;
    }

    public Guid Id { get; private set; }
    public Guid UserId { get; private set; }
    public Guid LegalDocumentId { get; private set; }
    public string DocumentVersion { get; private set; }
    public DateTimeOffset AcceptedAt { get; private set; }
    public AcceptanceSource AcceptanceSource { get; private set; }
}
