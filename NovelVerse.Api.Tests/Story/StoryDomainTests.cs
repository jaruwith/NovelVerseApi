using NovelVerse.Domain.Entities;
using NovelVerse.Domain.Enums;
using NovelVerse.Domain.Exceptions;

namespace NovelVerse.Api.Tests.Story;

public sealed class StoryDomainTests
{
    private static readonly DateTimeOffset Now = new(2026, 7, 21, 0, 0, 0, TimeSpan.Zero);

    [Fact]
    public void DraftSlugMayChange()
    {
        var story = CreateStory();

        story.Update("Title", "changed-slug", null, "th", StoryVisibility.Public,
            ContentRating.General, null, Now.AddMinutes(1));

        Assert.Equal("changed-slug", story.Slug);
    }

    [Fact]
    public void PublishedSlugMayNotChangeWhenUpdateIsCalledDirectly()
    {
        var story = CreateStory();
        story.Publish(Now.AddMinutes(1));

        var exception = Assert.Throws<StoryStateConflictException>(() =>
            story.Update("Title", "changed-slug", null, "th", StoryVisibility.Public,
                ContentRating.General, null, Now.AddMinutes(2)));

        Assert.Equal("Slug may be changed only while the story is DRAFT.", exception.Message);
        Assert.Equal("story-slug", story.Slug);
    }

    [Fact]
    public void DeletedStoryMayNotBeUpdated()
    {
        var story = CreateStory();
        story.Delete(Now.AddMinutes(1));

        Assert.Throws<StoryStateConflictException>(() =>
            story.Update("Changed", story.Slug, null, "th", StoryVisibility.Public,
                ContentRating.General, null, Now.AddMinutes(2)));
    }

    [Fact]
    public void InvalidDirectStateTransitionsAreRejected()
    {
        var draft = CreateStory();
        Assert.Throws<StoryStateConflictException>(() => draft.Archive(Now));
        Assert.Throws<StoryStateConflictException>(() => draft.Restore(Now));

        draft.Publish(Now);
        Assert.Throws<StoryStateConflictException>(() => draft.Publish(Now));
        Assert.Throws<StoryStateConflictException>(() => draft.Restore(Now));

        draft.Archive(Now);
        Assert.Throws<StoryStateConflictException>(() => draft.Archive(Now));
        Assert.Throws<StoryStateConflictException>(() => draft.Publish(Now));

        draft.Delete(Now);
        Assert.Throws<StoryStateConflictException>(() => draft.Delete(Now));
        Assert.Throws<StoryStateConflictException>(() => draft.Publish(Now));
        Assert.Throws<StoryStateConflictException>(() => draft.Archive(Now));
        Assert.Throws<StoryStateConflictException>(() => draft.Restore(Now));
    }

    private static NovelVerse.Domain.Entities.Story CreateStory() =>
        new(Guid.NewGuid(), Guid.NewGuid(), "Title", "story-slug", null, "th",
            StoryVisibility.Public, ContentRating.General, null, Now);
}
