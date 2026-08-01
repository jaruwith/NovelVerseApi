using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.Http.Timeouts;
using NovelVerse.Api.Configuration;
using NovelVerse.Api.Extensions;
using NovelVerse.Application.Features.CreatorDashboard;

namespace NovelVerse.Api.Controllers;

[ApiController]
[Authorize]
[Route(ApiRoutes.Base + "/creator/dashboard")]
public sealed class CreatorDashboardController(
    GetCreatorDashboardQueryHandler handler) : ControllerBase
{
    [HttpGet]
    [EnableRateLimiting("creator-dashboard-read")]
    [RequestTimeout("creator-dashboard")]
    [ProducesResponseType<CreatorDashboardResponse>(StatusCodes.Status200OK, "application/json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status429TooManyRequests, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status504GatewayTimeout, "application/problem+json")]
    public async Task<ActionResult<CreatorDashboardResponse>> Get(CancellationToken ct)
    {
        Response.Headers.CacheControl = "private, no-store";
        return Ok(await handler.HandleAsync(
            new GetCreatorDashboardQuery(User.GetUserId()),
            ct));
    }
}
