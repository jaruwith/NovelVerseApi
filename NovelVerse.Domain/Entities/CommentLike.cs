namespace NovelVerse.Domain.Entities;

public sealed class CommentLike
{
    private CommentLike() { }

    public CommentLike(Guid id, Guid userId, Guid commentId, DateTimeOffset createdAt)
    {
        if (id == Guid.Empty || userId == Guid.Empty || commentId == Guid.Empty)
            throw new ArgumentException("Comment Like identity values must not be empty.");
        Id = id;
        UserId = userId;
        CommentId = commentId;
        CreatedAt = createdAt;
    }

    public Guid Id { get; private set; }
    public Guid UserId { get; private set; }
    public Guid CommentId { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
}
