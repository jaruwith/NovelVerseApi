using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using NovelVerse.Api.Configuration;
using NovelVerse.Api.Extensions;
using NovelVerse.Application.Features.Comment.DTO;
using NovelVerse.Application.Features.Comment.Interfaces;
using NovelVerse.Application.Features.Comment.Requests;
using NovelVerse.Application.Features.Comment.Responses;
using NovelVerse.Domain.Enums;
using NovelVerse.Application.Features.Moderation.Interfaces;
using NovelVerse.Application.Features.Moderation.Requests;
using NovelVerse.Application.Features.Moderation.Responses;

namespace NovelVerse.Api.Controllers;

[ApiController, Authorize, Route(ApiRoutes.Base)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class CommunityCommentsController(
    ICommentService comments,
    ICommunityInteractionService interactions,
    IModerationReportService reports) : ControllerBase
{
    private const int MaximumRequestBytes = 16 * 1024;

    [AllowAnonymous]
    [HttpGet("stories/{creatorSlug}/{storySlug}/comments")]
    [ProducesResponseType(typeof(CommentPageResponse), StatusCodes.Status200OK, "application/json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError, "application/problem+json")]
    public async Task<ActionResult<CommentPageResponse>> ListStoryRoots(
        string creatorSlug,
        string storySlug,
        [FromQuery] CommentSort sort = CommentSort.Oldest,
        [FromQuery] string? cursor = null,
        [FromQuery] int pageSize = 20,
        CancellationToken cancellationToken = default)
    {
        var viewerUserId = OptionalViewerUserId();
        NoStore();
        return Ok(await comments.ListRootsAsync(
            CommunityTargetIdentity.Story(creatorSlug, storySlug),
            viewerUserId, sort, cursor, pageSize, cancellationToken));
    }

    [AllowAnonymous]
    [HttpGet("stories/{creatorSlug}/{storySlug}/episodes/{episodeSlug}/comments")]
    [ProducesResponseType(typeof(CommentPageResponse), StatusCodes.Status200OK, "application/json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError, "application/problem+json")]
    public async Task<ActionResult<CommentPageResponse>> ListEpisodeRoots(
        string creatorSlug,
        string storySlug,
        string episodeSlug,
        [FromQuery] CommentSort sort = CommentSort.Oldest,
        [FromQuery] string? cursor = null,
        [FromQuery] int pageSize = 20,
        CancellationToken cancellationToken = default)
    {
        var viewerUserId = OptionalViewerUserId();
        NoStore();
        return Ok(await comments.ListRootsAsync(
            CommunityTargetIdentity.Episode(creatorSlug, storySlug, episodeSlug),
            viewerUserId, sort, cursor, pageSize, cancellationToken));
    }

    [AllowAnonymous]
    [HttpGet("comments/{commentId:guid}/replies")]
    [ProducesResponseType(typeof(CommentPageResponse), StatusCodes.Status200OK, "application/json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError, "application/problem+json")]
    public async Task<ActionResult<CommentPageResponse>> ListReplies(
        Guid commentId,
        [FromQuery] string? cursor = null,
        [FromQuery] int pageSize = 20,
        CancellationToken cancellationToken = default)
    {
        var viewerUserId = OptionalViewerUserId();
        NoStore();
        return Ok(await comments.ListRepliesAsync(
            commentId, viewerUserId, cursor, pageSize, cancellationToken));
    }

    [HttpPost("stories/{creatorSlug}/{storySlug}/comments")]
    [EnableRateLimiting("community-create")]
    [RequestSizeLimit(MaximumRequestBytes)]
    [ProducesResponseType(typeof(CommentResponse), StatusCodes.Status201Created, "application/json")]
    [ProducesResponseType(typeof(CommentResponse), StatusCodes.Status200OK, "application/json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status413PayloadTooLarge, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError, "application/problem+json")]
    public Task<ActionResult<CommentResponse>> CreateStoryRoot(
        string creatorSlug, string storySlug, CreateCommentRequest request, CancellationToken cancellationToken) =>
        CreateRoot(CommunityTargetIdentity.Story(creatorSlug, storySlug), request, cancellationToken);

    [HttpPost("stories/{creatorSlug}/{storySlug}/episodes/{episodeSlug}/comments")]
    [EnableRateLimiting("community-create")]
    [RequestSizeLimit(MaximumRequestBytes)]
    [ProducesResponseType(typeof(CommentResponse), StatusCodes.Status201Created, "application/json")]
    [ProducesResponseType(typeof(CommentResponse), StatusCodes.Status200OK, "application/json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status413PayloadTooLarge, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError, "application/problem+json")]
    public Task<ActionResult<CommentResponse>> CreateEpisodeRoot(
        string creatorSlug, string storySlug, string episodeSlug,
        CreateCommentRequest request, CancellationToken cancellationToken) =>
        CreateRoot(CommunityTargetIdentity.Episode(creatorSlug, storySlug, episodeSlug), request, cancellationToken);

    [HttpPost("comments/{commentId:guid}/replies")]
    [EnableRateLimiting("community-create")]
    [RequestSizeLimit(MaximumRequestBytes)]
    [ProducesResponseType(typeof(CommentResponse), StatusCodes.Status201Created, "application/json")]
    [ProducesResponseType(typeof(CommentResponse), StatusCodes.Status200OK, "application/json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status413PayloadTooLarge, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError, "application/problem+json")]
    public async Task<ActionResult<CommentResponse>> CreateReply(
        Guid commentId, CreateCommentRequest request, CancellationToken cancellationToken)
    {
        NoStore();
        var result = await comments.CreateReplyAsync(
            User.GetUserId(), commentId, request, RequiredHeader("Idempotency-Key"), cancellationToken);
        return CreatedOrReplay(result);
    }

    [HttpPatch("comments/{commentId:guid}")]
    [EnableRateLimiting("community-edit")]
    [RequestSizeLimit(MaximumRequestBytes)]
    [ProducesResponseType(typeof(CommentResponse), StatusCodes.Status200OK, "application/json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status413PayloadTooLarge, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError, "application/problem+json")]
    public async Task<ActionResult<CommentResponse>> Edit(
        Guid commentId, EditCommentRequest request, CancellationToken cancellationToken)
    {
        NoStore();
        var response = await comments.EditAsync(
            User.GetUserId(), commentId, request, RequiredHeader("If-Match"), cancellationToken);
        Response.Headers.ETag = response.EditTag;
        return Ok(response);
    }

    [HttpDelete("comments/{commentId:guid}")]
    [EnableRateLimiting("community-delete")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError, "application/problem+json")]
    public async Task<IActionResult> Delete(Guid commentId, CancellationToken cancellationToken)
    {
        NoStore();
        await comments.DeleteAsync(
            User.GetUserId(), commentId, RequiredHeader("If-Match"), cancellationToken);
        return NoContent();
    }

    [HttpPut("comments/{commentId:guid}/like")]
    [EnableRateLimiting("community-like")]
    [ProducesResponseType(typeof(CommentLikeResponse), StatusCodes.Status200OK, "application/json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError, "application/problem+json")]
    public async Task<ActionResult<CommentLikeResponse>> Like(Guid commentId, CancellationToken cancellationToken)
    {
        NoStore();
        return Ok(await interactions.LikeAsync(User.GetUserId(), commentId, cancellationToken));
    }

    [HttpDelete("comments/{commentId:guid}/like")]
    [EnableRateLimiting("community-like")]
    [ProducesResponseType(typeof(CommentLikeResponse), StatusCodes.Status200OK, "application/json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError, "application/problem+json")]
    public async Task<ActionResult<CommentLikeResponse>> Unlike(Guid commentId, CancellationToken cancellationToken)
    {
        NoStore();
        return Ok(await interactions.UnlikeAsync(User.GetUserId(), commentId, cancellationToken));
    }

    [HttpPost("comments/{commentId:guid}/reports")]
    [EnableRateLimiting("community-report")]
    [RequestSizeLimit(MaximumRequestBytes)]
    [ProducesResponseType(typeof(ModerationReportResponse), StatusCodes.Status201Created, "application/json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status413PayloadTooLarge, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError, "application/problem+json")]
    public async Task<ActionResult<ModerationReportResponse>> Report(
        Guid commentId, CreateCommentReportRequest request, CancellationToken cancellationToken)
    {
        NoStore();
        var response = await reports.SubmitCommentAsync(User.GetUserId(), commentId, request, cancellationToken);
        return StatusCode(StatusCodes.Status201Created, response);
    }

    private async Task<ActionResult<CommentResponse>> CreateRoot(
        CommunityTargetIdentity target,
        CreateCommentRequest request,
        CancellationToken cancellationToken)
    {
        NoStore();
        var result = await comments.CreateRootAsync(
            User.GetUserId(), target, request, RequiredHeader("Idempotency-Key"), cancellationToken);
        return CreatedOrReplay(result);
    }

    private ActionResult<CommentResponse> CreatedOrReplay(CreateCommentResult result)
    {
        Response.Headers.ETag = result.Comment.EditTag;
        Response.Headers["Idempotent-Replay"] = result.IsReplay ? "true" : "false";
        return result.IsReplay ? Ok(result.Comment) : StatusCode(StatusCodes.Status201Created, result.Comment);
    }

    private string RequiredHeader(string name) => Request.Headers.TryGetValue(name, out var values)
        ? values.ToString()
        : string.Empty;

    private void RejectInvalidOptionalCredentials()
    {
        if (Request.Headers.ContainsKey("Authorization") && User.Identity?.IsAuthenticated != true)
            throw new UnauthorizedAccessException("The supplied access token is invalid.");
    }

    private Guid? OptionalViewerUserId()
    {
        RejectInvalidOptionalCredentials();
        return User.Identity?.IsAuthenticated == true ? User.GetUserId() : null;
    }

    private void NoStore() => Response.Headers.CacheControl = "no-store";
}
