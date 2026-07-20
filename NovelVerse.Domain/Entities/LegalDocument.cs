using NovelVerse.Domain.Enums;

namespace NovelVerse.Domain.Entities;

public sealed class LegalDocument
{
    private LegalDocument() { Version = Title = Content = string.Empty; }

    public LegalDocument(Guid id, LegalDocumentType documentType, string version, string title,
        string content, bool isRequired, bool isActive, DateTimeOffset effectiveAt, DateTimeOffset createdAt)
    {
        Id = id;
        DocumentType = documentType;
        Version = version;
        Title = title;
        Content = content;
        IsRequired = isRequired;
        IsActive = isActive;
        EffectiveAt = effectiveAt;
        CreatedAt = createdAt;
    }

    public Guid Id { get; private set; }
    public LegalDocumentType DocumentType { get; private set; }
    public string Version { get; private set; }
    public string Title { get; private set; }
    public string Content { get; private set; }
    public bool IsRequired { get; private set; }
    public bool IsActive { get; private set; }
    public DateTimeOffset EffectiveAt { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
}
