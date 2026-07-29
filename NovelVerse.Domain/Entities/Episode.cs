using NovelVerse.Domain.Enums;
using NovelVerse.Domain.Exceptions;

namespace NovelVerse.Domain.Entities;

public sealed class Episode
{
    private Episode() { Title = Slug = string.Empty; }

    public Episode(Guid id, Guid storyId, string title, string slug, int episodeNumber,
        int sortOrder, EpisodeVisibility visibility, string? synopsis, DateTimeOffset now)
    {
        if (episodeNumber < 1) throw new ArgumentOutOfRangeException(nameof(episodeNumber));
        if (sortOrder < 1) throw new ArgumentOutOfRangeException(nameof(sortOrder));
        Id = id; StoryId = storyId; Title = title; Slug = slug;
        EpisodeNumber = episodeNumber; SortOrder = sortOrder; Visibility = visibility;
        Synopsis = synopsis; Status = EpisodeStatus.Draft; CreatedAt = UpdatedAt = now;
    }

    public Guid Id { get; private set; }
    public Guid StoryId { get; private set; }
    public Story Story { get; private set; } = null!;
    public string Title { get; private set; }
    public string Slug { get; private set; }
    public int EpisodeNumber { get; private set; }
    public int SortOrder { get; private set; }
    public EpisodeStatus Status { get; private set; }
    public EpisodeVisibility Visibility { get; private set; }
    public string? Synopsis { get; private set; }
    public DateTimeOffset? PublishedAt { get; private set; }
    public DateTimeOffset? ArchivedAt { get; private set; }
    public DateTimeOffset? DeletedAt { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }
    public ModerationVisibility ModerationVisibility { get; private set; } = ModerationVisibility.Visible;
    public DateTimeOffset? ModerationUpdatedAt { get; private set; }
    public Guid? ModeratedByUserId { get; private set; }
    public int ModerationVersion { get; private set; }
    public int WordCount { get; private set; }
    public ICollection<EpisodeContentBlock> ContentBlocks { get; private set; } = [];
    public ICollection<ComicPage> ComicPages { get; private set; } = [];
    public VideoContent? VideoContent { get; private set; }

    public void Update(string title, string slug, int episodeNumber, int sortOrder,
        EpisodeVisibility visibility, string? synopsis, DateTimeOffset now)
    {
        EnsureNotDeleted("updated");
        if (episodeNumber < 1) throw new ArgumentOutOfRangeException(nameof(episodeNumber));
        if (sortOrder < 1) throw new ArgumentOutOfRangeException(nameof(sortOrder));
        if (Status == EpisodeStatus.Published && slug != Slug)
            throw new EpisodeStateConflictException("Slug cannot be changed for a PUBLISHED episode.");
        Title = title; Slug = slug; EpisodeNumber = episodeNumber; SortOrder = sortOrder;
        Visibility = visibility; Synopsis = synopsis; UpdatedAt = now;
    }

    public void Reorder(int sortOrder, DateTimeOffset now)
    {
        EnsureNotDeleted("reordered");
        if (sortOrder < 1) throw new ArgumentOutOfRangeException(nameof(sortOrder));
        SortOrder = sortOrder; UpdatedAt = now;
    }

    public void Publish(DateTimeOffset now)
        => Publish(now, false, false);

    public void Publish(DateTimeOffset now, bool novelContentRequired, bool hasTextContent,
        bool comicPagesRequired = false, bool hasComicPages = false,
        bool videoContentRequired = false, bool hasVideoContent = false)
    {
        EnsureTransition(EpisodeStatus.Draft, "published");
        if (novelContentRequired && !hasTextContent)
            throw new EpisodeStateConflictException(
                "A NOVEL episode requires at least one non-empty TEXT block before publishing.");
        if (comicPagesRequired && !hasComicPages)
            throw new EpisodeStateConflictException(
                "A COMIC episode requires at least one page before publishing.");
        if (videoContentRequired && !hasVideoContent)
            throw new EpisodeStateConflictException(
                "A VIDEO episode requires saved video content before publishing.");
        Status = EpisodeStatus.Published; PublishedAt ??= now; ArchivedAt = null; UpdatedAt = now;
    }

    public void SetWordCount(int wordCount, DateTimeOffset now)
    {
        EnsureNotDeleted("updated");
        if (wordCount < 0) throw new ArgumentOutOfRangeException(nameof(wordCount));
        WordCount = wordCount;
        UpdatedAt = now;
    }

    public void Archive(DateTimeOffset now)
    {
        EnsureTransition(EpisodeStatus.Published, "archived");
        Status = EpisodeStatus.Archived; ArchivedAt = now; UpdatedAt = now;
    }

    public void Restore(DateTimeOffset now)
    {
        EnsureTransition(EpisodeStatus.Archived, "restored");
        Status = EpisodeStatus.Draft; PublishedAt = null; ArchivedAt = null; UpdatedAt = now;
    }

    public void Delete(DateTimeOffset now)
    {
        EnsureNotDeleted("deleted");
        Status = EpisodeStatus.Deleted; DeletedAt = now; UpdatedAt = now;
    }

    public void Hide(Guid moderatorId, DateTimeOffset now)
    {
        if (ModerationVisibility == ModerationVisibility.Hidden) throw new ModerationStateConflictException("The episode is already hidden.");
        ModerationVisibility = ModerationVisibility.Hidden; ModeratedByUserId = moderatorId;
        ModerationUpdatedAt = UpdatedAt = now; ModerationVersion++;
    }
    public void RestoreVisibility(Guid moderatorId, DateTimeOffset now)
    {
        if (ModerationVisibility == ModerationVisibility.Visible) throw new ModerationStateConflictException("The episode is already visible.");
        ModerationVisibility = ModerationVisibility.Visible; ModeratedByUserId = moderatorId;
        ModerationUpdatedAt = UpdatedAt = now; ModerationVersion++;
    }

    private void EnsureTransition(EpisodeStatus required, string operation)
    {
        EnsureNotDeleted(operation);
        if (Status != required)
            throw new EpisodeStateConflictException(
                $"Episode can be {operation} only from {required.ToString().ToUpperInvariant()}.");
    }

    private void EnsureNotDeleted(string operation)
    {
        if (Status == EpisodeStatus.Deleted)
            throw new EpisodeStateConflictException($"A deleted episode cannot be {operation}.");
    }
}
