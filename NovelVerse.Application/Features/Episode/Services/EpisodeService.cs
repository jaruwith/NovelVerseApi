using NovelVerse.Application.Common.Exceptions;
using NovelVerse.Application.Common.Pagination;
using NovelVerse.Application.Features.Episode.Interfaces;
using NovelVerse.Application.Features.Episode.Requests;
using NovelVerse.Application.Features.Episode.Responses;
using NovelVerse.Application.Features.Story.Interfaces;
using NovelVerse.Application.Features.Story.Services;
using NovelVerse.Domain.Entities;
using NovelVerse.Domain.Enums;

namespace NovelVerse.Application.Features.Episode.Services;

public sealed class EpisodeService(IEpisodeQuery query, IStoryUnitOfWork unitOfWork) : IEpisodeService
{
    public Task<CreatorEpisodeResponse> CreateAsync(Guid userId, Guid storyId, CreateEpisodeRequest request, CancellationToken ct)
    {
        Validate(request.Title, request.Slug, request.Synopsis, request.EpisodeNumber, request.SortOrder ?? 1);
        return unitOfWork.ExecuteAsync(async token =>
        {
            await RequireCreator(userId, token);
            await OwnedStory(userId, storyId, token);
            if (await query.NumberExistsAsync(storyId, request.EpisodeNumber, null, token))
                throw new ConflictException("EpisodeNumber is already in use for this story.");
            var generated = string.IsNullOrWhiteSpace(request.Slug);
            var slug = generated ? SlugGenerator.Generate(request.Title) : request.Slug!.Trim();
            if (string.IsNullOrWhiteSpace(slug)) throw Field("slug", "Slug cannot be empty after normalization.");
            if (generated)
            {
                var root = slug; var suffix = 2;
                while (await query.SlugExistsAsync(storyId, slug, null, token)) slug = $"{root}-{suffix++}";
            }
            else if (await query.SlugExistsAsync(storyId, slug, null, token))
                throw new ConflictException("The supplied episode slug is already in use for this story.");
            var now = DateTimeOffset.UtcNow;
            var episode = new Domain.Entities.Episode(Guid.NewGuid(), storyId, request.Title.Trim(), slug,
                request.EpisodeNumber, request.SortOrder ?? await query.NextSortOrderAsync(storyId, token),
                request.Visibility, Trim(request.Synopsis), now);
            query.Add(episode);
            return Map(episode);
        }, ct);
    }

    public async Task<PagedResponse<CreatorEpisodeResponse>> CreatorListAsync(Guid userId, Guid storyId, int page, int pageSize, CancellationToken ct)
    {
        await RequireCreator(userId, ct); await OwnedStory(userId, storyId, ct);
        new PaginationRequest(page, pageSize).Validate();
        var (items, total) = await query.CreatorListAsync(storyId, page, pageSize, ct);
        return PagedResponse<CreatorEpisodeResponse>.Create(items.Select(Map).ToArray(), page, pageSize, total);
    }

    public async Task<CreatorEpisodeResponse> CreatorDetailAsync(Guid userId, Guid storyId, Guid episodeId, CancellationToken ct)
    {
        await RequireCreator(userId, ct);
        return Map(await Owned(userId, storyId, episodeId, ct));
    }

    public Task<CreatorEpisodeResponse> UpdateAsync(Guid userId, Guid storyId, Guid episodeId, UpdateEpisodeRequest request, CancellationToken ct)
    {
        Validate(request.Title, request.Slug, request.Synopsis, request.EpisodeNumber, request.SortOrder);
        return unitOfWork.ExecuteAsync(async token =>
        {
            await RequireCreator(userId, token);
            var episode = await Owned(userId, storyId, episodeId, token);
            var slug = request.Slug?.Trim() ?? episode.Slug;
            if (slug != episode.Slug && await query.SlugExistsAsync(storyId, slug, episodeId, token))
                throw new ConflictException("The supplied episode slug is already in use for this story.");
            if (request.EpisodeNumber != episode.EpisodeNumber &&
                await query.NumberExistsAsync(storyId, request.EpisodeNumber, episodeId, token))
                throw new ConflictException("EpisodeNumber is already in use for this story.");
            episode.Update(request.Title.Trim(), slug, request.EpisodeNumber, request.SortOrder,
                request.Visibility, Trim(request.Synopsis), DateTimeOffset.UtcNow);
            return Map(episode);
        }, ct);
    }

    public Task<CreatorEpisodeResponse> PublishAsync(Guid u, Guid s, Guid e, CancellationToken ct) =>
        Transition(u, s, e, x => x.Publish(DateTimeOffset.UtcNow,
            x.Story.StoryType == StoryType.Novel,
            x.ContentBlocks.Any(block => block.BlockType == EpisodeContentBlockType.Text &&
                                         !string.IsNullOrWhiteSpace(block.TextContent)),
            x.Story.StoryType == StoryType.Comic,
            x.ComicPages.Count > 0,
            x.Story.StoryType == StoryType.Video,
            x.VideoContent is not null), ct);
    public Task<CreatorEpisodeResponse> ArchiveAsync(Guid u, Guid s, Guid e, CancellationToken ct) => Transition(u, s, e, x => x.Archive(DateTimeOffset.UtcNow), ct);
    public Task<CreatorEpisodeResponse> RestoreAsync(Guid u, Guid s, Guid e, CancellationToken ct) => Transition(u, s, e, x => x.Restore(DateTimeOffset.UtcNow), ct);

    public Task<IReadOnlyCollection<CreatorEpisodeResponse>> ReorderAsync(Guid userId, Guid storyId, ReorderEpisodesRequest request, CancellationToken ct) =>
        unitOfWork.ExecuteAsync<IReadOnlyCollection<CreatorEpisodeResponse>>(async token =>
        {
            await RequireCreator(userId, token); await OwnedStory(userId, storyId, token);
            var episodes = await query.AllActiveAsync(storyId, token);
            if (request.EpisodeIds.Count != request.EpisodeIds.Distinct().Count())
                throw Field("episodeIds", "Duplicate Episode IDs are not allowed.");
            if (request.EpisodeIds.Count != episodes.Count ||
                !request.EpisodeIds.ToHashSet().SetEquals(episodes.Select(x => x.Id)))
                throw Field("episodeIds", "Reorder must contain every non-deleted Episode ID from this Story exactly once.");
            var byId = episodes.ToDictionary(x => x.Id); var now = DateTimeOffset.UtcNow;
            for (var i = 0; i < request.EpisodeIds.Count; i++) byId[request.EpisodeIds.ElementAt(i)].Reorder(i + 1, now);
            return request.EpisodeIds.Select(id => Map(byId[id])).ToArray();
        }, ct);

    public async Task DeleteAsync(Guid userId, Guid storyId, Guid episodeId, CancellationToken ct) =>
        _ = await unitOfWork.ExecuteAsync(async token =>
        {
            await RequireCreator(userId, token); var episode = await Owned(userId, storyId, episodeId, token);
            var now = DateTimeOffset.UtcNow;
            episode.Delete(now);
            episode.Story.Touch(now);
            return true;
        }, ct);

    public async Task<PagedResponse<PublicEpisodeResponse>> PublicListAsync(string creatorSlug, string storySlug, int page, int pageSize, CancellationToken ct)
    {
        new PaginationRequest(page, pageSize).Validate();
        if (!await query.PublishedStoryExistsAsync(creatorSlug, storySlug, ct))
            throw new NotFoundException("Story was not found.");
        var (items, total) = await query.PublicListAsync(creatorSlug, storySlug, page, pageSize, ct);
        return PagedResponse<PublicEpisodeResponse>.Create(items.Select(MapPublic).ToArray(), page, pageSize, total);
    }

    public async Task<PublicEpisodeResponse> PublicDetailAsync(string creatorSlug, string storySlug, string episodeSlug, CancellationToken ct) =>
        MapPublic(await query.PublicDetailAsync(creatorSlug, storySlug, episodeSlug, ct) ??
            throw new NotFoundException("Episode was not found."));

    private Task<CreatorEpisodeResponse> Transition(Guid u, Guid s, Guid e, Action<Domain.Entities.Episode> action, CancellationToken ct) =>
        unitOfWork.ExecuteAsync(async token =>
        {
            await RequireCreator(u, token);
            var episode = await Owned(u, s, e, token);
            action(episode);
            episode.Story.Touch(episode.UpdatedAt);
            return Map(episode);
        }, ct);

    private async Task RequireCreator(Guid id, CancellationToken ct)
    {
        var (user, profile) = await query.GetCreatorAsync(id, ct);
        if (user?.Status != UserStatus.Active) throw new ForbiddenException("An ACTIVE user account is required.");
        if (string.IsNullOrWhiteSpace(profile?.DisplayName) || string.IsNullOrWhiteSpace(profile.CreatorSlug))
            throw new ValidationException("Creator profile setup is incomplete.",
                new Dictionary<string, string[]> { ["creatorProfile"] = ["A complete creator profile is required."] });
    }
    private async Task<NovelVerse.Domain.Entities.Story> OwnedStory(Guid u, Guid s, CancellationToken ct) =>
        await query.FindOwnedStoryAsync(u, s, ct) ?? throw new NotFoundException("Story was not found.");
    private async Task<Domain.Entities.Episode> Owned(Guid u, Guid s, Guid e, CancellationToken ct) =>
        await query.FindOwnedAsync(u, s, e, ct) ?? throw new NotFoundException("Episode was not found.");
    private static void Validate(string title, string? slug, string? synopsis, int number, int order)
    {
        var errors = new Dictionary<string, string[]>();
        if (string.IsNullOrWhiteSpace(title) || title.Trim().Length > 200) errors["title"] = ["Title is required and must not exceed 200 characters."];
        if (slug is not null && (slug.Length > 200 || !SlugGenerator.IsValid(slug))) errors["slug"] = ["Slug must be lowercase URL-safe kebab-case and at most 200 characters."];
        if (synopsis?.Length > 2000) errors["synopsis"] = ["Synopsis must not exceed 2000 characters."];
        if (number < 1) errors["episodeNumber"] = ["EpisodeNumber must be at least 1."];
        if (order < 1) errors["sortOrder"] = ["SortOrder must be at least 1."];
        if (errors.Count > 0) throw new ValidationException("Episode input is invalid.", errors);
    }
    private static ValidationException Field(string key, string message) => new("Episode input is invalid.", new Dictionary<string, string[]> { [key] = [message] });
    private static string? Trim(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    private static CreatorEpisodeResponse Map(Domain.Entities.Episode e) => new(e.Id, e.StoryId, e.Title, e.Slug, e.EpisodeNumber, e.SortOrder, e.Status, e.Visibility, e.Synopsis, e.PublishedAt, e.ArchivedAt, e.CreatedAt, e.UpdatedAt, e.WordCount);
    private static PublicEpisodeResponse MapPublic(Domain.Entities.Episode e) => new(e.Id, e.Title, e.Slug, e.EpisodeNumber, e.SortOrder, e.Visibility, e.Synopsis, e.PublishedAt!.Value, e.UpdatedAt, e.WordCount);
}
