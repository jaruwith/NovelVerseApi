using Microsoft.AspNetCore.Mvc;
using NovelVerse.Api.Configuration;
using NovelVerse.Application.Common.Pagination;
using NovelVerse.Application.Features.Story.Interfaces;
using NovelVerse.Application.Features.Story.Requests;
using NovelVerse.Application.Features.Story.Responses;
using NovelVerse.Domain.Enums;

namespace NovelVerse.Api.Controllers;

[ApiController]
[Route(ApiRoutes.Base + "/stories")]
public sealed class StoriesController(IStoryService service) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<PagedResponse<PublicStoryResponse>>> List(
        [FromQuery] string? q,
        [FromQuery] string? categorySlug,
        [FromQuery] string? tag,
        [FromQuery] string? tagSlug,
        [FromQuery] string? creatorSlug,
        [FromQuery] string? languageCode,
        [FromQuery] ContentRating? contentRating,
        [FromQuery] StoryType? storyType,
        [FromQuery] string sort = "LATEST",
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        CancellationToken ct = default) =>
        Ok(await service.GetPublicListAsync(
            new(q, categorySlug, tag ?? tagSlug, creatorSlug, languageCode, contentRating,
                storyType, sort, page, pageSize), ct));

    [HttpGet("{creatorSlug}/{storySlug}")]
    public async Task<ActionResult<PublicStoryResponse>> Get(
        string creatorSlug,
        string storySlug,
        CancellationToken ct) =>
        Ok(await service.GetPublicAsync(creatorSlug, storySlug, ct));
}
