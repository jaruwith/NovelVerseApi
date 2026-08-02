using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.Timeouts;
using Microsoft.AspNetCore.Mvc;
using NovelVerse.Api.Configuration;
using NovelVerse.Application.Common.Pagination;
using NovelVerse.Application.Features.Episode.Interfaces;
using NovelVerse.Application.Features.Episode.Responses;
using NovelVerse.Application.Features.NovelContent.Interfaces;
using NovelVerse.Application.Features.NovelContent.Responses;
using NovelVerse.Application.Features.ComicPages.Interfaces;
using NovelVerse.Application.Features.ComicPages.Responses;
using NovelVerse.Application.Features.VideoContent.Interfaces;
using NovelVerse.Application.Features.VideoContent.Responses;
using NovelVerse.Application.Features.ReaderNavigation;

namespace NovelVerse.Api.Controllers;

[ApiController]
[Route(ApiRoutes.Base + "/stories/{creatorSlug}/{storySlug}/episodes")]
public sealed class EpisodesController(
    IEpisodeService service,
    INovelContentService contentService,
    IComicPageService comicPages,
    IVideoContentService videoContent,
    GetCreatorEpisodeNavigationQueryHandler navigationHandler) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<PagedResponse<PublicEpisodeResponse>>> List(string creatorSlug, string storySlug,
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20, CancellationToken ct = default) =>
        Ok(await service.PublicListAsync(creatorSlug, storySlug, page, pageSize, ct));
    [HttpGet("{episodeSlug}")]
    public async Task<ActionResult<PublicEpisodeResponse>> Get(string creatorSlug, string storySlug, string episodeSlug, CancellationToken ct) =>
        Ok(await service.PublicDetailAsync(creatorSlug, storySlug, episodeSlug, ct));
    [HttpGet("{episodeSlug}/content")]
    public async Task<ActionResult<NovelContentResponse>> GetContent(
        string creatorSlug, string storySlug, string episodeSlug, CancellationToken ct) =>
        Ok(await contentService.GetPublicAsync(creatorSlug, storySlug, episodeSlug, ct));
    [HttpGet("{episodeSlug}/comic-pages")]
    public async Task<ActionResult<ComicPagesResponse>> GetComicPages(
        string creatorSlug, string storySlug, string episodeSlug, CancellationToken ct) =>
        Ok(await comicPages.GetPublicAsync(creatorSlug, storySlug, episodeSlug, ct));
    [HttpGet("{episodeSlug}/video-content")]
    public async Task<ActionResult<VideoContentResponse>> GetVideoContent(
        string creatorSlug, string storySlug, string episodeSlug, CancellationToken ct) =>
        Ok(await videoContent.GetPublicAsync(creatorSlug, storySlug, episodeSlug, ct));

    [HttpGet("{episodeSlug}/navigation")]
    [AllowAnonymous]
    [RequestTimeout("reader-navigation")]
    [ProducesResponseType<CreatorEpisodeNavigationResponse>(StatusCodes.Status200OK, "application/json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status504GatewayTimeout, "application/problem+json")]
    public async Task<ActionResult<CreatorEpisodeNavigationResponse>> GetNavigation(
        string creatorSlug,
        string storySlug,
        string episodeSlug,
        CancellationToken ct)
    {
        Response.Headers.CacheControl = "no-store";
        return Ok(await navigationHandler.HandleAsync(
            new GetCreatorEpisodeNavigationQuery(creatorSlug, storySlug, episodeSlug),
            ct));
    }
}
