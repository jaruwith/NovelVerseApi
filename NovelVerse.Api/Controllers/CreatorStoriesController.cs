using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using NovelVerse.Api.Configuration;
using NovelVerse.Api.Extensions;
using NovelVerse.Application.Common.Pagination;
using NovelVerse.Application.Features.Story.Interfaces;
using NovelVerse.Application.Features.Story.Requests;
using NovelVerse.Application.Features.Story.Responses;
using NovelVerse.Domain.Enums;

namespace NovelVerse.Api.Controllers;

[ApiController]
[Authorize]
[Route(ApiRoutes.Base + "/creator/stories")]
public sealed class CreatorStoriesController(IStoryService service) : ControllerBase
{
    [HttpPost]
    public async Task<ActionResult<StoryResponse>> Create(
        CreateStoryRequest request,
        CancellationToken ct)
    {
        var result = await service.CreateAsync(User.GetUserId(), request, ct);
        return CreatedAtAction(nameof(Get), new { storyId = result.Id }, result);
    }

    [HttpGet]
    public async Task<ActionResult<PagedResponse<StorySummaryResponse>>> List(
        [FromQuery] StoryStatus? status,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        CancellationToken ct = default) =>
        Ok(await service.GetCreatorListAsync(
            User.GetUserId(), new(status, page, pageSize), ct));

    [HttpGet("{storyId:guid}")]
    public async Task<ActionResult<StoryResponse>> Get(Guid storyId, CancellationToken ct) =>
        Ok(await service.GetCreatorAsync(User.GetUserId(), storyId, ct));

    [HttpPut("{storyId:guid}")]
    public async Task<ActionResult<StoryResponse>> Update(
        Guid storyId,
        UpdateStoryRequest request,
        CancellationToken ct) =>
        Ok(await service.UpdateAsync(User.GetUserId(), storyId, request, ct));

    [HttpPost("{storyId:guid}/publish")]
    public async Task<ActionResult<StoryResponse>> Publish(Guid storyId, CancellationToken ct) =>
        Ok(await service.PublishAsync(User.GetUserId(), storyId, ct));

    [HttpPost("{storyId:guid}/archive")]
    public async Task<ActionResult<StoryResponse>> Archive(Guid storyId, CancellationToken ct) =>
        Ok(await service.ArchiveAsync(User.GetUserId(), storyId, ct));

    [HttpPost("{storyId:guid}/restore")]
    public async Task<ActionResult<StoryResponse>> Restore(Guid storyId, CancellationToken ct) =>
        Ok(await service.RestoreAsync(User.GetUserId(), storyId, ct));

    [HttpDelete("{storyId:guid}")]
    public async Task<IActionResult> Delete(Guid storyId, CancellationToken ct)
    {
        await service.DeleteAsync(User.GetUserId(), storyId, ct);
        return NoContent();
    }
}
