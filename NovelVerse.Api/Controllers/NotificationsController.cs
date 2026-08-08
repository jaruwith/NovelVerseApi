using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.Timeouts;
using Microsoft.AspNetCore.Mvc;
using NovelVerse.Api.Configuration;
using NovelVerse.Api.Extensions;
using NovelVerse.Api.RateLimiting;
using NovelVerse.Application.Features.Notifications;

namespace NovelVerse.Api.Controllers;

[ApiController, Authorize, Route(ApiRoutes.Base + "/notifications")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[RequestTimeout("notifications")]
public sealed class NotificationsController(
    INotificationService notifications,
    NotificationsRateLimiter rateLimiter,
    TimeProvider clock) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType(typeof(NotificationPageResponse), StatusCodes.Status200OK, "application/json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status504GatewayTimeout, "application/problem+json")]
    public async Task<ActionResult<NotificationPageResponse>> Feed(
        [FromQuery] NotificationFeedFilter filter = NotificationFeedFilter.All,
        [FromQuery] int pageSize = 20,
        [FromQuery] string? cursor = null,
        CancellationToken cancellationToken = default)
    {
        var recipient = User.GetUserId();
        if (!Acquire(NotificationRateLimitPolicy.Feed, recipient, out var rejection)) return rejection!;
        NoStore();
        return Ok(await notifications.GetFeedAsync(recipient, filter, pageSize, cursor, cancellationToken));
    }

    [HttpGet("unread-count")]
    [ProducesResponseType(typeof(NotificationUnreadCountResponse), StatusCodes.Status200OK, "application/json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status504GatewayTimeout, "application/problem+json")]
    public async Task<ActionResult<NotificationUnreadCountResponse>> UnreadCount(
        CancellationToken cancellationToken)
    {
        var recipient = User.GetUserId();
        if (!Acquire(NotificationRateLimitPolicy.UnreadCount, recipient, out var rejection)) return rejection!;
        NoStore();
        return Ok(await notifications.GetUnreadCountAsync(recipient, cancellationToken));
    }

    [HttpPut("{notificationId:guid}/read")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status504GatewayTimeout, "application/problem+json")]
    public async Task<IActionResult> MarkRead(Guid notificationId, CancellationToken cancellationToken)
    {
        var recipient = User.GetUserId();
        if (!Acquire(NotificationRateLimitPolicy.MarkOne, recipient, out var rejection)) return rejection!;
        NoStore();
        await notifications.MarkReadAsync(recipient, notificationId, cancellationToken);
        return NoContent();
    }

    [HttpPut("read-all")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status504GatewayTimeout, "application/problem+json")]
    public async Task<IActionResult> MarkAllRead(CancellationToken cancellationToken)
    {
        var requestCutoffUtc = clock.GetUtcNow().ToUniversalTime();
        var recipient = User.GetUserId();
        if (!Acquire(NotificationRateLimitPolicy.MarkAll, recipient, out var rejection)) return rejection!;
        NoStore();
        await notifications.MarkAllReadAsync(recipient, requestCutoffUtc, cancellationToken);
        return NoContent();
    }

    private bool Acquire(
        NotificationRateLimitPolicy policy,
        Guid recipient,
        out ObjectResult? rejection)
    {
        if (rateLimiter.TryAcquire(policy, recipient, out var retryAfter))
        {
            rejection = null;
            return true;
        }

        Response.Headers.RetryAfter = retryAfter.ToString();
        NoStore();
        rejection = StatusCode(StatusCodes.Status429TooManyRequests, new ProblemDetails
        {
            Status = StatusCodes.Status429TooManyRequests,
            Title = "Too many requests",
            Detail = "Notification requests are temporarily rate limited.",
            Instance = Request.Path,
            Extensions = { ["errorCode"] = "rate_limit_exceeded" }
        });
        return false;
    }

    private void NoStore() => Response.Headers.CacheControl = "private, no-store";
}
