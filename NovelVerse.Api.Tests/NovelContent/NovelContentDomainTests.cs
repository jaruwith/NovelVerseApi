using NovelVerse.Application.Features.NovelContent.Services;
using NovelVerse.Domain.Entities;
using NovelVerse.Domain.Enums;
using NovelVerse.Domain.Exceptions;

namespace NovelVerse.Api.Tests.NovelContent;

public sealed class NovelContentDomainTests
{
    private static readonly DateTimeOffset Now = new(2026, 7, 25, 0, 0, 0, TimeSpan.Zero);

    [Fact]
    public void BlockTypeInvariantsAreProtectedDirectly()
    {
        var episode = Guid.NewGuid();
        var text = new EpisodeContentBlock(Guid.NewGuid(), episode,
            EpisodeContentBlockType.Text, 1, "  hello  ", null, Now);
        Assert.Equal("hello", text.TextContent);
        Assert.Throws<ArgumentException>(() => new EpisodeContentBlock(Guid.NewGuid(), episode,
            EpisodeContentBlockType.Text, 1, " ", null, Now));
        Assert.Throws<ArgumentException>(() => new EpisodeContentBlock(Guid.NewGuid(), episode,
            EpisodeContentBlockType.Image, 1, null, null, Now));
        Assert.Throws<ArgumentException>(() => new EpisodeContentBlock(Guid.NewGuid(), episode,
            EpisodeContentBlockType.Divider, 1, "unsafe", null, Now));
    }

    [Fact]
    public void NovelPublishRequiresTextWhenDomainGuardIsEnabled()
    {
        var episode = new NovelVerse.Domain.Entities.Episode(Guid.NewGuid(), Guid.NewGuid(),
            "Episode", "episode", 1, 1, EpisodeVisibility.Public, null, Now);
        Assert.Throws<EpisodeStateConflictException>(() =>
            episode.Publish(Now, novelContentRequired: true, hasTextContent: false));
        episode.Publish(Now, novelContentRequired: true, hasTextContent: true);
        Assert.Equal(EpisodeStatus.Published, episode.Status);
    }

    [Theory]
    [InlineData("hello world 123", 3)]
    [InlineData("ภาษาไทย", 7)]
    [InlineData("hello ภาษาไทย world", 9)]
    public void WordCountIsDeterministicAndThaiIsNotOneWhitespaceToken(string text, int expected) =>
        Assert.Equal(expected, DeterministicWordCounter.Count(text));
}
