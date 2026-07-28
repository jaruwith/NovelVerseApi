using NovelVerse.Domain.Enums;
using NovelVerse.Domain.Exceptions;

namespace NovelVerse.Domain.Entities;

public sealed class Story
{
    private Story()
    {
        Title = Slug = LanguageCode = string.Empty;
    }

    public Story(
        Guid id,
        Guid creatorUserId,
        string title,
        string slug,
        string? synopsis,
        string languageCode,
        StoryVisibility visibility,
        ContentRating contentRating,
        Guid? coverMediaAssetId,
        DateTimeOffset now,
        StoryType storyType = StoryType.Novel,
        ReadingMode readingMode = ReadingMode.Vertical)
    {
        Id = id;
        CreatorUserId = creatorUserId;
        Title = title;
        Slug = slug;
        Synopsis = synopsis;
        LanguageCode = languageCode;
        Visibility = visibility;
        ContentRating = contentRating;
        CoverMediaAssetId = coverMediaAssetId;
        StoryType = storyType;
        ReadingMode = readingMode;
        Status = StoryStatus.Draft;
        CreatedAt = UpdatedAt = now;
    }

    public Guid Id { get; private set; }
    public Guid CreatorUserId { get; private set; }
    public string Title { get; private set; }
    public string Slug { get; private set; }
    public string? Synopsis { get; private set; }
    public string LanguageCode { get; private set; }
    public StoryStatus Status { get; private set; }
    public StoryVisibility Visibility { get; private set; }
    public ContentRating ContentRating { get; private set; }
    public Guid? CoverMediaAssetId { get; private set; }
    public StoryType StoryType { get; private set; }
    public ReadingMode ReadingMode { get; private set; }
    public DateTimeOffset? PublishedAt { get; private set; }
    public DateTimeOffset? ArchivedAt { get; private set; }
    public DateTimeOffset? DeletedAt { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }
    public ModerationVisibility ModerationVisibility { get; private set; } = ModerationVisibility.Visible;
    public DateTimeOffset? ModerationUpdatedAt { get; private set; }
    public Guid? ModeratedByUserId { get; private set; }
    public int ModerationVersion { get; private set; }
    public ICollection<StoryCategory> StoryCategories { get; private set; } = [];
    public ICollection<StoryTag> StoryTags { get; private set; } = [];
    public ICollection<Episode> Episodes { get; private set; } = [];

    public void Update(
        string title,
        string slug,
        string? synopsis,
        string languageCode,
        StoryVisibility visibility,
        ContentRating rating,
        Guid? coverMediaAssetId,
        DateTimeOffset now,
        StoryType? storyType = null,
        ReadingMode? readingMode = null)
    {
        EnsureNotDeleted("updated");
        if (Status != StoryStatus.Draft && !string.Equals(slug, Slug, StringComparison.Ordinal))
        {
            throw new StoryStateConflictException("Slug may be changed only while the story is DRAFT.");
        }

        Title = title;
        Slug = slug;
        Synopsis = synopsis;
        LanguageCode = languageCode;
        Visibility = visibility;
        ContentRating = rating;
        CoverMediaAssetId = coverMediaAssetId;
        if (storyType.HasValue && storyType.Value != StoryType)
        {
            if (Episodes.Count > 0)
                throw new StoryStateConflictException(
                    "StoryType cannot be changed after the first episode is created.");
            StoryType = storyType.Value;
        }
        if (readingMode.HasValue) ReadingMode = readingMode.Value;
        UpdatedAt = now;
    }

    public void Publish(DateTimeOffset now)
    {
        EnsureTransition(StoryStatus.Draft, "published");
        Status = StoryStatus.Published;
        PublishedAt ??= now;
        ArchivedAt = null;
        UpdatedAt = now;
    }

    public void Archive(DateTimeOffset now)
    {
        EnsureTransition(StoryStatus.Published, "archived");
        Status = StoryStatus.Archived;
        ArchivedAt = now;
        UpdatedAt = now;
    }

    public void Restore(DateTimeOffset now)
    {
        EnsureTransition(StoryStatus.Archived, "restored");
        Status = StoryStatus.Draft;
        ArchivedAt = null;
        PublishedAt = null;
        UpdatedAt = now;
    }

    public void Delete(DateTimeOffset now)
    {
        EnsureNotDeleted("deleted");
        Status = StoryStatus.Deleted;
        DeletedAt = now;
        UpdatedAt = now;
    }

    public void Touch(DateTimeOffset now)
    {
        EnsureNotDeleted("updated");
        UpdatedAt = now;
    }

    public void Hide(Guid moderatorId, DateTimeOffset now)
    {
        if (ModerationVisibility == ModerationVisibility.Hidden) throw new ModerationStateConflictException("The story is already hidden.");
        ModerationVisibility = ModerationVisibility.Hidden; ModeratedByUserId = moderatorId;
        ModerationUpdatedAt = UpdatedAt = now; ModerationVersion++;
    }
    public void RestoreVisibility(Guid moderatorId, DateTimeOffset now)
    {
        if (ModerationVisibility == ModerationVisibility.Visible) throw new ModerationStateConflictException("The story is already visible.");
        ModerationVisibility = ModerationVisibility.Visible; ModeratedByUserId = moderatorId;
        ModerationUpdatedAt = UpdatedAt = now; ModerationVersion++;
    }

    private void EnsureTransition(StoryStatus requiredStatus, string operation)
    {
        EnsureNotDeleted(operation);
        if (Status != requiredStatus)
        {
            throw new StoryStateConflictException(
                $"Story can be {operation} only from {requiredStatus.ToString().ToUpperInvariant()}.");
        }
    }

    private void EnsureNotDeleted(string operation)
    {
        if (Status == StoryStatus.Deleted)
        {
            throw new StoryStateConflictException($"A deleted story cannot be {operation}.");
        }
    }
}
