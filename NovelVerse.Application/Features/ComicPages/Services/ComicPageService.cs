using NovelVerse.Application.Common.Exceptions;
using NovelVerse.Application.Features.ComicPages.Interfaces;
using NovelVerse.Application.Features.ComicPages.Requests;
using NovelVerse.Application.Features.ComicPages.Responses;
using NovelVerse.Application.Features.Media.Interfaces;
using NovelVerse.Application.Features.Story.Interfaces;
using NovelVerse.Domain.Entities;
using NovelVerse.Domain.Enums;
using EpisodeEntity = NovelVerse.Domain.Entities.Episode;

namespace NovelVerse.Application.Features.ComicPages.Services;

public sealed class ComicPageService(IComicPageQuery query, IMediaAssetQuery media,
    IStoryUnitOfWork unitOfWork) : IComicPageService
{
    public async Task<ComicPagesResponse> GetCreatorAsync(Guid userId, Guid storyId,
        Guid episodeId, CancellationToken ct)
    {
        await RequireCreator(userId, ct);
        var episode = await Owned(userId, storyId, episodeId, ct);
        EnsureComic(episode);
        return await Map(episode, ct);
    }

    public Task<ComicPagesResponse> ReplaceAsync(Guid userId, Guid storyId, Guid episodeId,
        ReplaceComicPagesRequest request, CancellationToken ct)
    {
        if (request.Pages is null)
            throw Field("pages", "Pages is required.");
        if (request.Pages.Any(x => x.MediaAssetId == Guid.Empty))
            throw Field("pages", "Every page requires MediaAssetId.");
        if (request.Pages.Select(x => x.MediaAssetId).Distinct().Count() != request.Pages.Count)
            throw Field("pages", "Duplicate MediaAssetIds are not allowed.");
        return unitOfWork.ExecuteAsync(async token =>
        {
            await RequireCreator(userId, token);
            var episode = await Owned(userId, storyId, episodeId, token);
            EnsureComic(episode);
            if (episode.ContentBlocks.Count > 0)
                throw new ConflictException("A COMIC episode cannot contain Novel content blocks.");
            var ids = request.Pages.Select(x => x.MediaAssetId).ToArray();
            var assets = await media.FindActiveAsync(ids, token);
            foreach (var id in ids)
                if (!assets.TryGetValue(id, out var asset) || asset.OwnerUserId != userId ||
                    asset.Purpose != MediaAssetPurpose.ComicPage)
                    throw Field("pages", "Every page requires an ACTIVE COMIC_PAGE media asset owned by the story creator.");
            var now = DateTimeOffset.UtcNow;
            var pages = request.Pages.Select((x, index) =>
                new ComicPage(Guid.NewGuid(), episodeId, index + 1, x.MediaAssetId, now)).ToArray();
            query.RemoveRange(episode.ComicPages);
            episode.ComicPages.Clear();
            query.AddRange(pages);
            return Map(episode, pages, assets);
        }, ct);
    }

    public async Task<ComicPagesResponse> GetPublicAsync(string creatorSlug, string storySlug,
        string episodeSlug, CancellationToken ct)
    {
        var episode = await query.FindPublicAsync(creatorSlug, storySlug, episodeSlug, ct) ??
            throw new NotFoundException("Comic pages were not found.");
        EnsureComic(episode);
        return await Map(episode, ct);
    }

    private async Task RequireCreator(Guid userId, CancellationToken ct)
    {
        var (user, profile) = await query.GetCreatorAsync(userId, ct);
        if (user?.Status != UserStatus.Active) throw new ForbiddenException("An ACTIVE user account is required.");
        if (string.IsNullOrWhiteSpace(profile?.DisplayName) || string.IsNullOrWhiteSpace(profile.CreatorSlug))
            throw new ValidationException("Creator profile setup is incomplete.",
                new Dictionary<string, string[]> { ["creatorProfile"] = ["A complete creator profile is required."] });
    }

    private async Task<EpisodeEntity> Owned(Guid userId, Guid storyId, Guid episodeId, CancellationToken ct) =>
        await query.FindOwnedAsync(userId, storyId, episodeId, ct) ??
        throw new NotFoundException("Episode was not found.");

    private static void EnsureComic(EpisodeEntity episode)
    {
        if (episode.Story.StoryType != StoryType.Comic)
            throw Field("storyType", "StoryType must be COMIC.");
    }

    private async Task<ComicPagesResponse> Map(EpisodeEntity episode, CancellationToken ct)
    {
        var assets = await media.FindActiveAsync(episode.ComicPages.Select(x => x.MediaAssetId), ct);
        return Map(episode, episode.ComicPages, assets);
    }

    private static ComicPagesResponse Map(EpisodeEntity episode, IEnumerable<ComicPage> pages,
        IReadOnlyDictionary<Guid, MediaAsset> assets) =>
        new(episode.Id, pages.OrderBy(x => x.SortOrder).Select(x =>
        {
            var asset = assets[x.MediaAssetId];
            return new ComicPageResponse(x.Id, x.SortOrder, x.MediaAssetId,
                $"/api/v1/media-assets/{asset.Id}/content", asset.Width, asset.Height,
                asset.MimeType, x.CreatedAt, x.UpdatedAt);
        }).ToArray());

    private static ValidationException Field(string key, string message) =>
        new("Comic pages are invalid.", new Dictionary<string, string[]> { [key] = [message] });
}
