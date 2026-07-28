using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using NovelVerse.Api.Configuration;
using NovelVerse.Api.Extensions;
using NovelVerse.Application.Features.Moderation.Interfaces;
using NovelVerse.Application.Features.Moderation.Requests;
using NovelVerse.Application.Features.Moderation.Responses;

namespace NovelVerse.Api.Controllers;

[ApiController, Authorize(Policy = "ModeratorOnly")]
[Route(ApiRoutes.Base + "/moderation/actions")]
public sealed class ModerationActionsController(IModerationActionService service) : ControllerBase
{
    [HttpPost("hide")]
    [ProducesResponseType<ModerationActionResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ModerationActionResponse>> Hide(
        ModerationActionRequest request, CancellationToken ct) =>
        Ok(await service.HideAsync(User.GetUserId(), request, ct));

    [HttpPost("restore")]
    [ProducesResponseType<ModerationActionResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ModerationActionResponse>> Restore(
        ModerationActionRequest request, CancellationToken ct) =>
        Ok(await service.RestoreAsync(User.GetUserId(), request, ct));
}
