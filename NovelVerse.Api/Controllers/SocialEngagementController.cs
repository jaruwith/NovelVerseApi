using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using NovelVerse.Api.Configuration;
using NovelVerse.Api.Extensions;
using NovelVerse.Application.Features.Social;

namespace NovelVerse.Api.Controllers;

[ApiController, Authorize, Route(ApiRoutes.Base)]
public sealed class SocialEngagementController(ISocialEngagementService service) : ControllerBase
{
    [AllowAnonymous, HttpGet("social/stories/{storyId:guid}/like-state")]
    [ProducesResponseType(typeof(SocialStateResponse), StatusCodes.Status200OK, "application/json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound, "application/problem+json")]
    public async Task<SocialStateResponse> LikeState(Guid storyId, CancellationToken ct)
        => new(storyId, await service.IsLikedAsync(User.Identity?.IsAuthenticated == true ? User.GetUserId() : null, storyId, ct), DateTimeOffset.UtcNow);
    [AllowAnonymous, HttpGet("social/creators/by-slug/{slug}/follow-state")]
    [ProducesResponseType(typeof(SocialStateResponse), StatusCodes.Status200OK, "application/json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound, "application/problem+json")]
    public async Task<SocialStateResponse> FollowState(string slug, CancellationToken ct)
        => new(Guid.Empty, await service.IsFollowingBySlugAsync(User.Identity?.IsAuthenticated == true ? User.GetUserId() : null, slug, ct), DateTimeOffset.UtcNow);

    [HttpPut("stories/{storyId:guid}/like")]
    [EnableRateLimiting("social-mutation")]
    [ProducesResponseType(typeof(SocialStateResponse), StatusCodes.Status200OK, "application/json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests, "application/problem+json")]
    public Task<SocialStateResponse> Like(Guid storyId, CancellationToken ct) => service.LikeAsync(User.GetUserId(), storyId, ct);
    [HttpDelete("stories/{storyId:guid}/like")]
    [EnableRateLimiting("social-mutation")]
    [ProducesResponseType(typeof(SocialStateResponse), StatusCodes.Status200OK, "application/json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests, "application/problem+json")]
    public Task<SocialStateResponse> Unlike(Guid storyId, CancellationToken ct) => service.UnlikeAsync(User.GetUserId(), storyId, ct);
    [HttpPut("creators/{creatorProfileId:guid}/follow")]
    [EnableRateLimiting("social-mutation")]
    [ProducesResponseType(typeof(SocialStateResponse), StatusCodes.Status200OK, "application/json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests, "application/problem+json")]
    public Task<SocialStateResponse> Follow(Guid creatorProfileId, CancellationToken ct) => service.FollowAsync(User.GetUserId(), creatorProfileId, ct);
    [HttpDelete("creators/{creatorProfileId:guid}/follow")]
    [EnableRateLimiting("social-mutation")]
    [ProducesResponseType(typeof(SocialStateResponse), StatusCodes.Status200OK, "application/json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests, "application/problem+json")]
    public Task<SocialStateResponse> Unfollow(Guid creatorProfileId, CancellationToken ct) => service.UnfollowAsync(User.GetUserId(), creatorProfileId, ct);
    [HttpPut("creators/by-slug/{slug}/follow")]
    [EnableRateLimiting("social-mutation")]
    [ProducesResponseType(typeof(SocialStateResponse), StatusCodes.Status200OK, "application/json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests, "application/problem+json")]
    public Task<SocialStateResponse> FollowSlug(string slug, CancellationToken ct) => service.FollowBySlugAsync(User.GetUserId(), slug, ct);
    [HttpDelete("creators/by-slug/{slug}/follow")]
    [EnableRateLimiting("social-mutation")]
    [ProducesResponseType(typeof(SocialStateResponse), StatusCodes.Status200OK, "application/json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests, "application/problem+json")]
    public Task<SocialStateResponse> UnfollowSlug(string slug, CancellationToken ct) => service.UnfollowBySlugAsync(User.GetUserId(), slug, ct);
}
