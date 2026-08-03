using NovelVerse.Domain.Enums;
using NovelVerse.Domain.Exceptions;

namespace NovelVerse.Domain.Entities;

public sealed class Comment
{
    private Comment()
    {
        CreationIdempotencyKeyHash = [];
        CreationRequestHash = [];
    }

    private Comment(
        Guid id,
        Guid threadId,
        Guid? parentCommentId,
        Guid authorUserId,
        string body,
        bool isSpoiler,
        byte[] idempotencyKeyHash,
        byte[] requestHash,
        DateTimeOffset now)
    {
        if (id == Guid.Empty || threadId == Guid.Empty || authorUserId == Guid.Empty)
            throw new ArgumentException("Comment identity values must not be empty.");
        if (parentCommentId == id)
            throw new ArgumentException("A Comment cannot be its own parent.");
        ArgumentException.ThrowIfNullOrWhiteSpace(body);
        RequireHash(idempotencyKeyHash, nameof(idempotencyKeyHash));
        RequireHash(requestHash, nameof(requestHash));

        Id = id;
        ThreadId = threadId;
        ParentCommentId = parentCommentId;
        AuthorUserId = authorUserId;
        Body = body;
        IsSpoiler = isSpoiler;
        DeletionKind = CommentDeletionKind.None;
        ModerationVisibility = ModerationVisibility.Visible;
        CreatedAt = UpdatedAt = now;
        CreationIdempotencyKeyHash = idempotencyKeyHash.ToArray();
        CreationRequestHash = requestHash.ToArray();
    }

    public Guid Id { get; private set; }
    public Guid ThreadId { get; private set; }
    public CommunityThread Thread { get; private set; } = null!;
    public Guid? ParentCommentId { get; private set; }
    public Comment? ParentComment { get; private set; }
    public ICollection<Comment> Replies { get; private set; } = [];
    public Guid? AuthorUserId { get; private set; }
    public string? Body { get; private set; }
    public bool IsSpoiler { get; private set; }
    public CommentDeletionKind DeletionKind { get; private set; }
    public ModerationVisibility ModerationVisibility { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }
    public DateTimeOffset? EditedAt { get; private set; }
    public DateTimeOffset? DeletedAt { get; private set; }
    public DateTimeOffset? ModerationUpdatedAt { get; private set; }
    public Guid? ModeratedByUserId { get; private set; }
    public int Version { get; private set; }
    public byte[] CreationIdempotencyKeyHash { get; private set; }
    public byte[] CreationRequestHash { get; private set; }

    public bool IsRoot => ParentCommentId is null;
    public bool IsActive => DeletionKind == CommentDeletionKind.None;
    public bool IsAuthorTombstone => DeletionKind == CommentDeletionKind.Author;
    public bool IsAccountTombstone => DeletionKind == CommentDeletionKind.Account;

    public static Comment CreateRoot(
        Guid id,
        Guid threadId,
        Guid authorUserId,
        string body,
        bool isSpoiler,
        byte[] idempotencyKeyHash,
        byte[] requestHash,
        DateTimeOffset now) =>
        new(id, threadId, null, authorUserId, body, isSpoiler,
            idempotencyKeyHash, requestHash, now);

    public static Comment CreateReply(
        Guid id,
        Guid threadId,
        Guid parentCommentId,
        Guid authorUserId,
        string body,
        bool isSpoiler,
        byte[] idempotencyKeyHash,
        byte[] requestHash,
        DateTimeOffset now) =>
        new(id, threadId, parentCommentId, authorUserId, body, isSpoiler,
            idempotencyKeyHash, requestHash, now);

    public bool Edit(string body, bool isSpoiler, DateTimeOffset now)
    {
        if (!IsActive)
            throw new CommentStateConflictException("A deleted Comment cannot be edited.");
        if (ModerationVisibility != ModerationVisibility.Visible)
            throw new CommentStateConflictException("A hidden Comment cannot be edited.");
        ArgumentException.ThrowIfNullOrWhiteSpace(body);

        if (string.Equals(Body, body, StringComparison.Ordinal) && IsSpoiler == isSpoiler)
            return false;

        Body = body;
        IsSpoiler = isSpoiler;
        EditedAt ??= now;
        UpdatedAt = now;
        Version++;
        return true;
    }

    public bool DeleteByAuthor(DateTimeOffset now)
    {
        if (IsAuthorTombstone)
            return false;
        if (!IsActive)
            throw new CommentStateConflictException("The Comment is no longer author-deletable.");
        if (ModerationVisibility != ModerationVisibility.Visible)
            throw new CommentStateConflictException("A hidden Comment cannot be author-deleted.");

        Body = null;
        IsSpoiler = false;
        DeletionKind = CommentDeletionKind.Author;
        DeletedAt = UpdatedAt = now;
        Version++;
        return true;
    }

    public void PrepareAccountTombstone(DateTimeOffset now)
    {
        Body = null;
        IsSpoiler = false;
        AuthorUserId = null;
        DeletionKind = CommentDeletionKind.Account;
        DeletedAt ??= now;
        UpdatedAt = now;
        Version++;
    }

    public void Hide(Guid moderatorUserId, DateTimeOffset now)
    {
        if (!IsActive || ModerationVisibility == ModerationVisibility.Hidden)
            throw new CommentStateConflictException("The Comment cannot be hidden from its current state.");
        ModerationVisibility = ModerationVisibility.Hidden;
        ModeratedByUserId = moderatorUserId;
        ModerationUpdatedAt = UpdatedAt = now;
        Version++;
    }

    public void RestoreVisibility(Guid moderatorUserId, DateTimeOffset now)
    {
        if (!IsActive)
            throw new CommentStateConflictException("Deleted Comment content cannot be restored.");
        if (ModerationVisibility != ModerationVisibility.Hidden)
            throw new CommentStateConflictException("The Comment is not hidden.");
        ModerationVisibility = ModerationVisibility.Visible;
        ModeratedByUserId = moderatorUserId;
        ModerationUpdatedAt = UpdatedAt = now;
        Version++;
    }

    private static void RequireHash(byte[] value, string name)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (value.Length != 32)
            throw new ArgumentException("SHA-256 hashes must contain exactly 32 bytes.", name);
    }
}
