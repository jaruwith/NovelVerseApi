namespace NovelVerse.Domain.Entities;

public sealed class CommunityThread
{
    private CommunityThread()
    {
    }

    private CommunityThread(Guid id, Guid? storyId, Guid? episodeId, DateTimeOffset createdAt)
    {
        if ((storyId is null) == (episodeId is null))
            throw new ArgumentException("A Community thread must target exactly one Story or Episode.");

        Id = id;
        StoryId = storyId;
        EpisodeId = episodeId;
        CreatedAt = createdAt;
    }

    public Guid Id { get; private set; }
    public Guid? StoryId { get; private set; }
    public Story? Story { get; private set; }
    public Guid? EpisodeId { get; private set; }
    public Episode? Episode { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }

    public static CommunityThread ForStory(Guid id, Guid storyId, DateTimeOffset createdAt) =>
        new(id, storyId, null, createdAt);

    public static CommunityThread ForEpisode(Guid id, Guid episodeId, DateTimeOffset createdAt) =>
        new(id, null, episodeId, createdAt);
}
