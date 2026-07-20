using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using NovelVerse.Api.Configuration;
using NovelVerse.Application.Features.Identity.Interfaces;
using NovelVerse.Application.Features.Identity.Requests;
using NovelVerse.Application.Features.Identity.Responses;

namespace NovelVerse.Api.Controllers;

[DevelopmentOnlyController]
[ApiController]
[AllowAnonymous]
[Tags("Development Authentication")]
[Route(ApiRoutes.Base + "/dev/auth")]
public sealed class DevelopmentAuthController(IUserService userService) : ControllerBase
{
    [HttpPost("social-sign-in")]
    [EndpointSummary("Development-only simulated social sign-in")]
    [EndpointDescription("Development-only test endpoint. This is not Google or Facebook OAuth and is not mapped outside Development.")]
    [ProducesResponseType<DevelopmentSignInResponse>(StatusCodes.Status200OK)]
    public async Task<ActionResult<DevelopmentSignInResponse>> SocialSignIn(
        DevelopmentSocialSignInRequest request,
        CancellationToken cancellationToken) =>
        Ok(await userService.DevelopmentSocialSignInAsync(request, cancellationToken));
}
