using NovelVerse.Application.Common.Exceptions;
using NovelVerse.Application.Features.NovelContent.Interfaces;
using NovelVerse.Application.Features.NovelContent.Requests;
using NovelVerse.Application.Features.NovelContent.Responses;
using NovelVerse.Application.Features.Story.Interfaces;
using NovelVerse.Domain.Entities;
using NovelVerse.Domain.Enums;
using NovelVerse.Domain.Rules;
using NovelVerse.Application.Features.Media.Interfaces;
using EpisodeEntity = NovelVerse.Domain.Entities.Episode;

namespace NovelVerse.Application.Features.NovelContent.Services;

public sealed class NovelContentService(INovelContentQuery query, IStoryUnitOfWork unitOfWork,
    IMediaAssetQuery mediaAssets)
    : INovelContentService
{
    public Task<NovelContentResponse> ReplaceAsync(Guid userId, Guid storyId, Guid episodeId,
        ReplaceNovelContentRequest request, CancellationToken ct)
    {
        Validate(request);
        return unitOfWork.ExecuteAsync(async token =>
        {
            await RequireCreator(userId, token);
            var episode = await Owned(userId, storyId, episodeId, token);
            EnsureNovel(episode);
            var requestedMediaIds = request.Blocks!.Where(x => x.Type == EpisodeContentBlockType.Image)
                .Select(x => x.MediaAssetId!.Value).Distinct().ToArray();
            var availableMedia = await mediaAssets.FindActiveAsync(requestedMediaIds, token);
            foreach (var id in requestedMediaIds)
            {
                if (!availableMedia.TryGetValue(id, out var asset) ||
                    asset.OwnerUserId != userId ||
                    asset.Purpose != MediaAssetPurpose.NovelContent)
                    throw Field("blocks", "IMAGE requires an ACTIVE NOVEL_CONTENT media asset owned by the story creator.");
            }
            var now = DateTimeOffset.UtcNow;
            var blocks = request.Blocks!.Select((block, index) =>
                new EpisodeContentBlock(Guid.NewGuid(), episode.Id, block.Type, index + 1,
                    block.TextContent, block.MediaAssetId, now)).ToArray();
            query.RemoveRange(episode.ContentBlocks);
            episode.ContentBlocks.Clear();
            query.AddRange(blocks);
            episode.SetWordCount(blocks.Where(x => x.BlockType == EpisodeContentBlockType.Text)
                .Sum(x => DeterministicWordCounter.Count(x.TextContent!)), now);
            return Map(episode, availableMedia);
        }, ct);
    }

    public async Task<NovelContentResponse> GetCreatorAsync(Guid userId, Guid storyId,
        Guid episodeId, CancellationToken ct)
    {
        await RequireCreator(userId, ct);
        var episode = await Owned(userId, storyId, episodeId, ct);
        EnsureNovel(episode);
        return await MapWithMedia(episode, ct);
    }

    public async Task<NovelContentResponse> GetPublicAsync(string creatorSlug, string storySlug,
        string episodeSlug, CancellationToken ct)
    {
        var episode = await query.FindPublicAsync(creatorSlug, storySlug, episodeSlug, ct) ??
            throw new NotFoundException("Episode content was not found.");
        EnsureNovel(episode);
        return await MapWithMedia(episode, ct);
    }

    private async Task RequireCreator(Guid userId, CancellationToken ct)
    {
        var (user, profile) = await query.GetCreatorAsync(userId, ct);
        if (user?.Status != UserStatus.Active)
            throw new ForbiddenException("An ACTIVE user account is required.");
        if (string.IsNullOrWhiteSpace(profile?.DisplayName) ||
            string.IsNullOrWhiteSpace(profile.CreatorSlug))
            throw new ValidationException("Creator profile setup is incomplete.",
                new Dictionary<string, string[]> { ["creatorProfile"] = ["A complete creator profile is required."] });
    }

    private async Task<EpisodeEntity> Owned(Guid userId, Guid storyId, Guid episodeId, CancellationToken ct) =>
        await query.FindOwnedAsync(userId, storyId, episodeId, ct) ??
        throw new NotFoundException("Episode was not found.");

    private static void EnsureNovel(EpisodeEntity episode)
    {
        if (episode.Story.StoryType != StoryType.Novel)
            throw new ValidationException("Novel content is supported only for NOVEL stories.",
                new Dictionary<string, string[]> { ["storyType"] = ["StoryType must be NOVEL."] });
    }

    private static void Validate(ReplaceNovelContentRequest request)
    {
        if (request.Blocks is null)
            throw Field("blocks", "Blocks is required.");
        var errors = new Dictionary<string, string[]>();
        var index = 0;
        foreach (var block in request.Blocks)
        {
            var key = $"blocks[{index++}]";
            switch (block.Type)
            {
                case EpisodeContentBlockType.Text:
                    if (string.IsNullOrWhiteSpace(block.TextContent))
                        errors[key] = ["TEXT requires non-empty TextContent."];
                    else if (block.TextContent.Trim().Length > 20_000)
                        errors[key] = ["TEXT TextContent must not exceed 20000 characters."];
                    else if (ContentTextRules.ContainsHtmlMarkup(block.TextContent))
                        errors[key] = ["TEXT must be plain text and cannot contain HTML markup."];
                    else if (block.MediaAssetId.HasValue)
                        errors[key] = ["TEXT MediaAssetId must be null."];
                    break;
                case EpisodeContentBlockType.Image:
                    if (!block.MediaAssetId.HasValue)
                        errors[key] = ["IMAGE requires MediaAssetId."];
                    else if (block.TextContent is not null)
                        errors[key] = ["IMAGE TextContent must be null."];
                    break;
                case EpisodeContentBlockType.Divider:
                    if (block.TextContent is not null || block.MediaAssetId.HasValue)
                        errors[key] = ["DIVIDER TextContent and MediaAssetId must be null."];
                    break;
                default:
                    errors[key] = ["Unsupported block type."];
                    break;
            }
        }
        if (errors.Count > 0) throw new ValidationException("Novel content is invalid.", errors);
    }

    private static ValidationException Field(string key, string message) =>
        new("Novel content is invalid.", new Dictionary<string, string[]> { [key] = [message] });

    private async Task<NovelContentResponse> MapWithMedia(EpisodeEntity episode, CancellationToken ct)
    {
        var media = await mediaAssets.FindActiveAsync(episode.ContentBlocks
            .Where(x => x.MediaAssetId.HasValue).Select(x => x.MediaAssetId!.Value), ct);
        return Map(episode, media);
    }

    private static NovelContentResponse Map(EpisodeEntity episode,
        IReadOnlyDictionary<Guid, MediaAsset>? media = null) =>
        new(episode.Id, episode.WordCount, episode.ContentBlocks.OrderBy(x => x.SortOrder)
            .Select(x =>
            {
                var asset = x.MediaAssetId.HasValue && media?.TryGetValue(x.MediaAssetId.Value, out var found) == true
                    ? found : null;
                return new NovelContentBlockResponse(x.Id, x.BlockType, x.SortOrder,
                    x.TextContent, x.MediaAssetId, x.CreatedAt, x.UpdatedAt,
                    asset is null ? null : $"/api/v1/media-assets/{asset.Id}/content",
                    asset?.Width, asset?.Height, asset?.MimeType);
            }).ToArray());
}
