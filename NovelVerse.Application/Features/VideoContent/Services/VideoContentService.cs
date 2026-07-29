using NovelVerse.Application.Common.Exceptions;
using NovelVerse.Application.Features.Story.Interfaces;
using NovelVerse.Application.Features.VideoContent.Interfaces;
using NovelVerse.Application.Features.VideoContent.Requests;
using NovelVerse.Application.Features.VideoContent.Responses;
using NovelVerse.Domain.Entities;
using NovelVerse.Domain.Enums;
using EpisodeEntity = NovelVerse.Domain.Entities.Episode;

namespace NovelVerse.Application.Features.VideoContent.Services;

public sealed class VideoContentService(IVideoContentQuery query, IStoryUnitOfWork unitOfWork)
    : IVideoContentService
{
    public async Task<VideoContentResponse?> GetCreatorAsync(Guid userId, Guid storyId,
        Guid episodeId, CancellationToken ct)
    {
        await RequireCreator(userId, ct);
        var episode = await Owned(userId, storyId, episodeId, ct);
        EnsureVideo(episode);
        return episode.VideoContent is null ? null : Map(episode.VideoContent);
    }

    public Task<VideoContentResponse> ReplaceAsync(Guid userId, Guid storyId, Guid episodeId,
        ReplaceVideoContentRequest request, CancellationToken ct) =>
        unitOfWork.ExecuteAsync(async token =>
        {
            await RequireCreator(userId, token);
            var episode = await Owned(userId, storyId, episodeId, token);
            EnsureVideo(episode);
            if (episode.ContentBlocks.Count > 0 || episode.ComicPages.Count > 0)
                throw new ConflictException("A VIDEO episode cannot contain Novel blocks or Comic pages.");
            var id = YouTubeUrlParser.ExtractVideoId(request.Url);
            if (request.Title?.Trim().Length > 200)
                throw new ValidationException("Video content is invalid.",
                    new Dictionary<string, string[]> { ["title"] = ["Title cannot exceed 200 characters."] });
            if (episode.VideoContent is not null) query.Remove(episode.VideoContent);
            var now = DateTimeOffset.UtcNow;
            var content = new Domain.Entities.VideoContent(Guid.NewGuid(), episodeId,
                VideoProvider.YouTube, id, request.Url!.Trim(), NullIfWhiteSpace(request.Title),
                $"https://i.ytimg.com/vi/{id}/hqdefault.jpg", null, now);
            query.Add(content);
            return Map(content);
        }, ct);

    public async Task<VideoContentResponse> GetPublicAsync(string creatorSlug, string storySlug,
        string episodeSlug, CancellationToken ct)
    {
        var episode = await query.FindPublicAsync(creatorSlug, storySlug, episodeSlug, ct) ??
            throw new NotFoundException("Video content was not found.");
        EnsureVideo(episode);
        return episode.VideoContent is null ? throw new NotFoundException("Video content was not found.")
            : Map(episode.VideoContent);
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

    private static void EnsureVideo(EpisodeEntity episode)
    {
        if (episode.Story.StoryType != StoryType.Video)
            throw new ValidationException("StoryType must be VIDEO.",
                new Dictionary<string, string[]> { ["storyType"] = ["StoryType must be VIDEO."] });
    }

    private static VideoContentResponse Map(Domain.Entities.VideoContent x) =>
        new(x.Id, x.EpisodeId, "YOUTUBE", x.VideoId, x.OriginalUrl, x.Title,
            x.ThumbnailUrl, x.DurationSeconds, x.CreatedAt, x.UpdatedAt);
    private static string? NullIfWhiteSpace(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
