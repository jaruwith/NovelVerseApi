using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using NovelVerse.Api.Configuration;
using NovelVerse.Api.Extensions;
using NovelVerse.Application.Common.Pagination;
using NovelVerse.Application.Features.Episode.Interfaces;
using NovelVerse.Application.Features.Episode.Requests;
using NovelVerse.Application.Features.Episode.Responses;
using NovelVerse.Application.Features.NovelContent.Interfaces;
using NovelVerse.Application.Features.NovelContent.Requests;
using NovelVerse.Application.Features.NovelContent.Responses;
using NovelVerse.Application.Features.ComicPages.Interfaces;
using NovelVerse.Application.Features.ComicPages.Requests;
using NovelVerse.Application.Features.ComicPages.Responses;
using NovelVerse.Application.Features.VideoContent.Interfaces;
using NovelVerse.Application.Features.VideoContent.Requests;
using NovelVerse.Application.Features.VideoContent.Responses;

namespace NovelVerse.Api.Controllers;

[ApiController, Authorize]
[Route(ApiRoutes.Base + "/creator/stories/{storyId:guid}/episodes")]
public sealed class CreatorEpisodesController(
    IEpisodeService service,
    INovelContentService contentService,
    IComicPageService comicPages,
    IVideoContentService videoContent) : ControllerBase
{
    [HttpPost]
    public async Task<ActionResult<CreatorEpisodeResponse>> Create(Guid storyId, CreateEpisodeRequest request, CancellationToken ct)
    {
        var result = await service.CreateAsync(User.GetUserId(), storyId, request, ct);
        return CreatedAtAction(nameof(Get), new { storyId, episodeId = result.Id }, result);
    }
    [HttpGet]
    public async Task<ActionResult<PagedResponse<CreatorEpisodeResponse>>> List(Guid storyId, [FromQuery] int page = 1, [FromQuery] int pageSize = 20, CancellationToken ct = default) =>
        Ok(await service.CreatorListAsync(User.GetUserId(), storyId, page, pageSize, ct));
    [HttpGet("{episodeId:guid}")]
    public async Task<ActionResult<CreatorEpisodeResponse>> Get(Guid storyId, Guid episodeId, CancellationToken ct) =>
        Ok(await service.CreatorDetailAsync(User.GetUserId(), storyId, episodeId, ct));
    [HttpPut("{episodeId:guid}")]
    public async Task<ActionResult<CreatorEpisodeResponse>> Update(Guid storyId, Guid episodeId, UpdateEpisodeRequest request, CancellationToken ct) =>
        Ok(await service.UpdateAsync(User.GetUserId(), storyId, episodeId, request, ct));
    [HttpPost("{episodeId:guid}/publish")]
    public async Task<ActionResult<CreatorEpisodeResponse>> Publish(Guid storyId, Guid episodeId, CancellationToken ct) => Ok(await service.PublishAsync(User.GetUserId(), storyId, episodeId, ct));
    [HttpPost("{episodeId:guid}/archive")]
    public async Task<ActionResult<CreatorEpisodeResponse>> Archive(Guid storyId, Guid episodeId, CancellationToken ct) => Ok(await service.ArchiveAsync(User.GetUserId(), storyId, episodeId, ct));
    [HttpPost("{episodeId:guid}/restore")]
    public async Task<ActionResult<CreatorEpisodeResponse>> Restore(Guid storyId, Guid episodeId, CancellationToken ct) => Ok(await service.RestoreAsync(User.GetUserId(), storyId, episodeId, ct));
    [HttpPost("reorder")]
    public async Task<ActionResult<IReadOnlyCollection<CreatorEpisodeResponse>>> Reorder(Guid storyId, ReorderEpisodesRequest request, CancellationToken ct) => Ok(await service.ReorderAsync(User.GetUserId(), storyId, request, ct));
    [HttpGet("{episodeId:guid}/content")]
    public async Task<ActionResult<NovelContentResponse>> GetContent(
        Guid storyId, Guid episodeId, CancellationToken ct) =>
        Ok(await contentService.GetCreatorAsync(User.GetUserId(), storyId, episodeId, ct));
    [HttpPut("{episodeId:guid}/content")]
    public async Task<ActionResult<NovelContentResponse>> ReplaceContent(
        Guid storyId, Guid episodeId, ReplaceNovelContentRequest request, CancellationToken ct) =>
        Ok(await contentService.ReplaceAsync(User.GetUserId(), storyId, episodeId, request, ct));
    [HttpGet("{episodeId:guid}/comic-pages")]
    public async Task<ActionResult<ComicPagesResponse>> GetComicPages(Guid storyId, Guid episodeId, CancellationToken ct) =>
        Ok(await comicPages.GetCreatorAsync(User.GetUserId(), storyId, episodeId, ct));
    [HttpPut("{episodeId:guid}/comic-pages")]
    public async Task<ActionResult<ComicPagesResponse>> ReplaceComicPages(Guid storyId, Guid episodeId,
        ReplaceComicPagesRequest request, CancellationToken ct) =>
        Ok(await comicPages.ReplaceAsync(User.GetUserId(), storyId, episodeId, request, ct));
    [HttpGet("{episodeId:guid}/video-content")]
    public async Task<ActionResult<VideoContentResponse?>> GetVideoContent(
        Guid storyId, Guid episodeId, CancellationToken ct) =>
        Ok(await videoContent.GetCreatorAsync(User.GetUserId(), storyId, episodeId, ct));
    [HttpPut("{episodeId:guid}/video-content")]
    public async Task<ActionResult<VideoContentResponse>> ReplaceVideoContent(
        Guid storyId, Guid episodeId, ReplaceVideoContentRequest request, CancellationToken ct) =>
        Ok(await videoContent.ReplaceAsync(User.GetUserId(), storyId, episodeId, request, ct));
    [HttpDelete("{episodeId:guid}")]
    public async Task<IActionResult> Delete(Guid storyId, Guid episodeId, CancellationToken ct) { await service.DeleteAsync(User.GetUserId(), storyId, episodeId, ct); return NoContent(); }
}
