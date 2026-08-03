namespace NovelVerse.Domain.Entities;

public sealed class CommentReportEvidence
{
    private CommentReportEvidence()
    {
        BodySnapshot = string.Empty;
        IntegrityHash = [];
        TargetType = NovelVerse.Domain.Enums.ModerationTargetType.Comment;
    }

    public CommentReportEvidence(
        Guid reportId,
        Guid commentId,
        string bodySnapshot,
        bool isSpoiler,
        DateTimeOffset commentCreatedAt,
        DateTimeOffset? commentEditedAt,
        DateTimeOffset evidenceCreatedAt,
        byte[] integrityHash)
    {
        if (reportId == Guid.Empty || commentId == Guid.Empty)
            throw new ArgumentException("Comment report evidence identity values must not be empty.");
        ArgumentException.ThrowIfNullOrWhiteSpace(bodySnapshot);
        if (integrityHash is not { Length: 32 })
            throw new ArgumentException("Evidence integrity hashes must contain exactly 32 bytes.", nameof(integrityHash));
        ReportId = reportId;
        CommentId = commentId;
        TargetType = NovelVerse.Domain.Enums.ModerationTargetType.Comment;
        BodySnapshot = bodySnapshot;
        IsSpoiler = isSpoiler;
        CommentCreatedAt = commentCreatedAt;
        CommentEditedAt = commentEditedAt;
        EvidenceCreatedAt = evidenceCreatedAt;
        IntegrityHash = integrityHash.ToArray();
    }

    public Guid ReportId { get; private set; }
    public Guid CommentId { get; private set; }
    public NovelVerse.Domain.Enums.ModerationTargetType TargetType { get; private set; }
    public Comment Comment { get; private set; } = null!;
    public string BodySnapshot { get; private set; }
    public bool IsSpoiler { get; private set; }
    public DateTimeOffset CommentCreatedAt { get; private set; }
    public DateTimeOffset? CommentEditedAt { get; private set; }
    public DateTimeOffset EvidenceCreatedAt { get; private set; }
    public byte[] IntegrityHash { get; private set; }
}
