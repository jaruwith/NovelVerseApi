using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using NovelVerse.Api.Configuration;
using NovelVerse.Api.Extensions;
using NovelVerse.Application.Common.Pagination;
using NovelVerse.Application.Features.ReaderState;

namespace NovelVerse.Api.Controllers;

[ApiController, Authorize]
[Route(ApiRoutes.Base + "/me")]
public sealed class ReaderStateController(IReaderStateService service) : ControllerBase
{
    [HttpPost("library/stories/{storyId:guid}")]
    public async Task<ActionResult<LibraryStoryResponse>> Add(Guid storyId, CancellationToken ct) =>
        Ok(await service.AddBookmarkAsync(User.GetUserId(), storyId, ct));
    [HttpDelete("library/stories/{storyId:guid}")]
    public async Task<IActionResult> Remove(Guid storyId, CancellationToken ct)
    {
        await service.RemoveBookmarkAsync(User.GetUserId(), storyId, ct); return NoContent();
    }
    [HttpGet("library")]
    public async Task<ActionResult<PagedResponse<LibraryStoryResponse>>> Library(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20, CancellationToken ct = default) =>
        Ok(await service.LibraryAsync(User.GetUserId(), page, pageSize, ct));
    [HttpPut("reading-progress")]
    public async Task<ActionResult<ReadingProgressResponse>> Upsert(
        UpsertReadingProgressRequest request, CancellationToken ct) =>
        Ok(await service.UpsertProgressAsync(User.GetUserId(), request, ct));
    [HttpGet("reading-progress")]
    public async Task<ActionResult<PagedResponse<ReadingProgressResponse>>> Progress(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20, CancellationToken ct = default)
    {
        Response.Headers.CacheControl = "private, no-store";
        return Ok(await service.ProgressAsync(User.GetUserId(), page, pageSize, ct));
    }
    [HttpGet("reading-progress/{storyId:guid}")]
    public async Task<ActionResult<ReadingProgressResponse>> Progress(Guid storyId, CancellationToken ct)
    {
        Response.Headers.CacheControl = "private, no-store";
        return Ok(await service.ProgressAsync(User.GetUserId(), storyId, ct));
    }
}
