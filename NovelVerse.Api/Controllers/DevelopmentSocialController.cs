using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using NovelVerse.Api.Configuration;
using NovelVerse.Api.Extensions;
using NovelVerse.Application.Features.Social;

namespace NovelVerse.Api.Controllers;

[DevelopmentOnlyController]
[ApiController]
[Authorize]
[Tags("Development Social")]
[Route(ApiRoutes.Base + "/dev/social")]
public sealed class DevelopmentSocialController(ISocialPrivacyService privacy) : ControllerBase
{
    [HttpDelete("privacy/unlink")]
    [EndpointSummary("Development-only current-viewer Social privacy unlink")]
    [EndpointDescription("Invokes the internal Social privacy boundary for the authenticated test actor. This controller is not mapped outside Development.")]
    [ProducesResponseType(typeof(SocialPrivacyResult), StatusCodes.Status200OK, "application/json")]
    public Task<SocialPrivacyResult> UnlinkCurrentViewer(CancellationToken ct) =>
        privacy.UnlinkUserAsync(User.GetUserId(), ct);
}
