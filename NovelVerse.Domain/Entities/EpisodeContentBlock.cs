using NovelVerse.Domain.Enums;
using NovelVerse.Domain.Rules;

namespace NovelVerse.Domain.Entities;

public sealed class EpisodeContentBlock
{
    private EpisodeContentBlock() { }

    public EpisodeContentBlock(Guid id, Guid episodeId, EpisodeContentBlockType blockType,
        int sortOrder, string? textContent, Guid? mediaAssetId, DateTimeOffset now)
    {
        if (sortOrder < 1) throw new ArgumentOutOfRangeException(nameof(sortOrder));
        switch (blockType)
        {
            case EpisodeContentBlockType.Text:
                textContent = textContent?.Trim();
                if (string.IsNullOrWhiteSpace(textContent) || textContent.Length > 20_000 ||
                    ContentTextRules.ContainsHtmlMarkup(textContent) ||
                    mediaAssetId.HasValue)
                    throw new ArgumentException("Invalid TEXT block.");
                break;
            case EpisodeContentBlockType.Image:
                if (!mediaAssetId.HasValue || textContent is not null)
                    throw new ArgumentException("Invalid IMAGE block.");
                break;
            case EpisodeContentBlockType.Divider:
                if (textContent is not null || mediaAssetId.HasValue)
                    throw new ArgumentException("Invalid DIVIDER block.");
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(blockType));
        }

        Id = id;
        EpisodeId = episodeId;
        BlockType = blockType;
        SortOrder = sortOrder;
        TextContent = textContent;
        MediaAssetId = mediaAssetId;
        CreatedAt = UpdatedAt = now;
    }

    public Guid Id { get; private set; }
    public Guid EpisodeId { get; private set; }
    public Episode Episode { get; private set; } = null!;
    public EpisodeContentBlockType BlockType { get; private set; }
    public int SortOrder { get; private set; }
    public string? TextContent { get; private set; }
    public Guid? MediaAssetId { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }
}
