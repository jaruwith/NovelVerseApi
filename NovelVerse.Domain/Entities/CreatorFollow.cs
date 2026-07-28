namespace NovelVerse.Domain.Entities;

public sealed class CreatorFollow
{
    private CreatorFollow() { }
    public CreatorFollow(Guid id, Guid followerUserId, Guid creatorProfileId, DateTimeOffset now)
    { Id = id; FollowerUserId = followerUserId; CreatorProfileId = creatorProfileId; CreatedAt = UpdatedAt = now; }
    public Guid Id { get; private set; }
    public Guid FollowerUserId { get; private set; }
    public Guid CreatorProfileId { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }
}
