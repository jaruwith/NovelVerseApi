using NovelVerse.Domain.Entities;
using NovelVerse.Domain.Enums;
using NovelVerse.Domain.Exceptions;

namespace NovelVerse.Api.Tests.Episode;

public sealed class EpisodeDomainTests
{
    private static readonly DateTimeOffset Now = new(2026, 7, 25, 0, 0, 0, TimeSpan.Zero);
    private static NovelVerse.Domain.Entities.Episode Create() =>
        new(Guid.NewGuid(), Guid.NewGuid(), "ตอนแรก", "ตอนแรก", 1, 1,
            EpisodeVisibility.Public, null, Now);

    [Fact]
    public void LifecycleGuardsAndTimestampsAreProtected()
    {
        var episode = Create();
        Assert.Throws<EpisodeStateConflictException>(() => episode.Archive(Now));
        Assert.Throws<EpisodeStateConflictException>(() => episode.Restore(Now));
        episode.Publish(Now.AddMinutes(1));
        Assert.NotNull(episode.PublishedAt);
        Assert.Throws<EpisodeStateConflictException>(() => episode.Publish(Now));
        episode.Archive(Now.AddMinutes(2));
        Assert.NotNull(episode.ArchivedAt);
        episode.Restore(Now.AddMinutes(3));
        Assert.Equal(EpisodeStatus.Draft, episode.Status);
        Assert.Null(episode.PublishedAt);
    }

    [Fact]
    public void PublishedSlugIsImmutable()
    {
        var episode = Create();
        episode.Publish(Now);
        Assert.Throws<EpisodeStateConflictException>(() => episode.Update(
            "Changed", "changed", 1, 1, EpisodeVisibility.Public, null, Now));
    }

    [Fact]
    public void DeletedEpisodeCannotBeChangedOrRestored()
    {
        var episode = Create();
        episode.Delete(Now);
        Assert.Equal(EpisodeStatus.Deleted, episode.Status);
        Assert.Throws<EpisodeStateConflictException>(() => episode.Update(
            "Changed", episode.Slug, 1, 1, EpisodeVisibility.Public, null, Now));
        Assert.Throws<EpisodeStateConflictException>(() => episode.Restore(Now));
    }
}
