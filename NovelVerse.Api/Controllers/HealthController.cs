using Microsoft.AspNetCore.Mvc;
using NovelVerse.Api.Configuration;
using NovelVerse.Application.Features.Health.Interfaces;
using NovelVerse.Application.Features.Health.Responses;

namespace NovelVerse.Api.Controllers;

[ApiController]
[Route(ApiRoutes.Base + "/health")]
public sealed class HealthController(IHealthService healthService) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<HealthResponse>(StatusCodes.Status200OK)]
    public async Task<ActionResult<HealthResponse>> Get(CancellationToken cancellationToken)
    {
        return Ok(await healthService.GetHealthAsync(cancellationToken));
    }
}
