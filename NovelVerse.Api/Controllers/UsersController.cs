using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using NovelVerse.Api.Configuration;
using NovelVerse.Api.Extensions;
using NovelVerse.Application.Features.Identity.Interfaces;
using NovelVerse.Application.Features.Identity.Requests;
using NovelVerse.Application.Features.Identity.Responses;

namespace NovelVerse.Api.Controllers;

[ApiController]
[Authorize]
[Route(ApiRoutes.Base + "/users")]
public sealed class UsersController(IUserService userService) : ControllerBase
{
    [HttpGet("me")]
    public async Task<ActionResult<CurrentUserResponse>> Me(CancellationToken cancellationToken) =>
        Ok(await userService.GetCurrentAsync(User.GetUserId(), cancellationToken));

    [HttpPut("me/profile")]
    public async Task<ActionResult<CurrentUserResponse>> UpdateProfile(
        UpdateUserProfileRequest request,
        CancellationToken cancellationToken) =>
        Ok(await userService.UpdateProfileAsync(User.GetUserId(), request, cancellationToken));
}
