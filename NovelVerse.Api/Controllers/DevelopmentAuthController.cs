using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using NovelVerse.Api.Configuration;
using NovelVerse.Application.Features.Identity.Interfaces;
using NovelVerse.Application.Features.Identity.Requests;
using NovelVerse.Application.Features.Identity.Responses;
using NovelVerse.Domain.Enums;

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

    [HttpPut("users/{userId:guid}/role")]
    [EndpointSummary("Development-only test role assignment")]
    public async Task<IActionResult> SetRole(Guid userId, DevelopmentRoleRequest request, CancellationToken ct)
    {
        await userService.SetDevelopmentRoleAsync(userId, request.Role, ct);
        return NoContent();
    }
}

public sealed record DevelopmentRoleRequest(UserRole Role);
