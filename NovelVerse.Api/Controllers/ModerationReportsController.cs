using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using NovelVerse.Api.Configuration;
using NovelVerse.Api.Extensions;
using NovelVerse.Application.Common.Pagination;
using NovelVerse.Application.Features.Moderation.Interfaces;
using NovelVerse.Application.Features.Moderation.Requests;
using NovelVerse.Application.Features.Moderation.Responses;
using NovelVerse.Domain.Enums;

namespace NovelVerse.Api.Controllers;

[ApiController, Authorize]
[Route(ApiRoutes.Base + "/moderation/reports")]
public sealed class ModerationReportsController(IModerationReportService service) : ControllerBase
{
    [HttpPost]
    [ProducesResponseType<ModerationReportResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ModerationReportResponse>> Submit(
        CreateModerationReportRequest request, CancellationToken ct)
    {
        var result = await service.SubmitAsync(User.GetUserId(), request, ct);
        return StatusCode(StatusCodes.Status201Created, result);
    }

    [HttpGet, Authorize(Policy = "ModeratorOnly")]
    [ProducesResponseType<PagedResponse<ModerationReportDetailResponse>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<PagedResponse<ModerationReportDetailResponse>>> List(
        [FromQuery] ModerationReportStatus? status, [FromQuery] ModerationTargetType? targetType,
        [FromQuery] ModerationReason? reason, [FromQuery] Guid? assignedModeratorUserId,
        [FromQuery] string sort = "NEWEST", [FromQuery] int page = 1, [FromQuery] int pageSize = 20,
        CancellationToken ct = default) =>
        Ok(await service.ListAsync(new(status, targetType, reason, assignedModeratorUserId, sort, page, pageSize), ct));

    [HttpGet("{reportId:guid}"), Authorize(Policy = "ModeratorOnly")]
    [ProducesResponseType<ModerationReportDetailResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ModerationReportDetailResponse>> Get(Guid reportId, CancellationToken ct) =>
        Ok(await service.GetAsync(reportId, ct));

    [HttpPatch("{reportId:guid}/workflow"), Authorize(Policy = "ModeratorOnly")]
    [ProducesResponseType<ModerationReportDetailResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ModerationReportDetailResponse>> Workflow(
        Guid reportId, ModerationWorkflowRequest request, CancellationToken ct) =>
        Ok(await service.WorkflowAsync(User.GetUserId(), reportId, request, ct));
}
