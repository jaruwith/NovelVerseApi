using NovelVerse.Application.Common.Exceptions;
using NovelVerse.Application.Common.Pagination;
using NovelVerse.Domain.Entities;
using NovelVerse.Domain.Enums;

namespace NovelVerse.Application.Features.ReaderState;

public sealed class ReaderStateService(IReaderStateQuery query, IReaderStateUnitOfWork unitOfWork)
    : IReaderStateService
{
    public async Task<LibraryStoryResponse> AddBookmarkAsync(Guid userId, Guid storyId, CancellationToken ct)
    {
        await unitOfWork.ExecuteAsync(async token =>
        {
            await RequireActive(userId, token);
            _ = await query.PublicStoryAsync(storyId, token) ?? throw new NotFoundException("Story was not found.");
            var existing = await query.BookmarkAsync(userId, storyId, token);
            if (existing is null) query.Add(new StoryBookmark(Guid.NewGuid(), userId, storyId, DateTimeOffset.UtcNow));
            return true;
        }, ct);
        return (await query.BookmarkResponseAsync(userId, storyId, ct))!;
    }

    public Task RemoveBookmarkAsync(Guid userId, Guid storyId, CancellationToken ct) =>
        unitOfWork.ExecuteAsync(async token =>
        {
            await RequireActive(userId, token);
            var existing = await query.BookmarkAsync(userId, storyId, token);
            if (existing is not null) query.Remove(existing);
            return true;
        }, ct);

    public async Task<PagedResponse<LibraryStoryResponse>> LibraryAsync(Guid userId, int page, int pageSize, CancellationToken ct)
    {
        await RequireActive(userId, ct); new PaginationRequest(page, pageSize).Validate();
        var (items, total) = await query.LibraryAsync(userId, page, pageSize, ct);
        return PagedResponse<LibraryStoryResponse>.Create(items, page, pageSize, total);
    }

    public async Task<ReadingProgressResponse> UpsertProgressAsync(Guid userId, UpsertReadingProgressRequest request, CancellationToken ct)
    {
        await unitOfWork.ExecuteAsync(async token =>
        {
            await RequireActive(userId, token);
            _ = await query.PublicEpisodeAsync(request.StoryId, request.EpisodeId, token) ??
                throw new NotFoundException("Published episode was not found.");
            var now = DateTimeOffset.UtcNow;
            var progress = await query.ProgressEntityAsync(userId, request.StoryId, token);
            if (progress is null) query.Add(new ReadingProgress(Guid.NewGuid(), userId, request.StoryId, request.EpisodeId, now));
            else progress.Access(request.EpisodeId, now);
            return true;
        }, ct);
        return (await query.ProgressResponseAsync(userId, request.StoryId, ct))!;
    }

    public async Task<PagedResponse<ReadingProgressResponse>> ProgressAsync(Guid userId, int page, int pageSize, CancellationToken ct)
    {
        await RequireActive(userId, ct); new PaginationRequest(page, pageSize).Validate();
        var (items, total) = await query.ProgressAsync(userId, page, pageSize, ct);
        return PagedResponse<ReadingProgressResponse>.Create(items, page, pageSize, total);
    }
    public async Task<ReadingProgressResponse> ProgressAsync(Guid userId, Guid storyId, CancellationToken ct)
    {
        await RequireActive(userId, ct);
        return await query.ProgressResponseAsync(userId, storyId, ct) ?? throw new NotFoundException("Reading progress was not found.");
    }
    private async Task RequireActive(Guid userId, CancellationToken ct)
    {
        if (await query.UserStatusAsync(userId, ct) != UserStatus.Active)
            throw new ForbiddenException("An ACTIVE user account is required.");
    }
}
