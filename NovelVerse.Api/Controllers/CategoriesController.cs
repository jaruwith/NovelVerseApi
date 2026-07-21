using Microsoft.AspNetCore.Mvc;
using NovelVerse.Api.Configuration;
using NovelVerse.Application.Features.Story.Interfaces;
using NovelVerse.Application.Features.Story.Responses;

namespace NovelVerse.Api.Controllers;

[ApiController]
[Route(ApiRoutes.Base + "/categories")]
public sealed class CategoriesController(IStoryService service) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<IReadOnlyCollection<CategoryResponse>>> List(
        CancellationToken ct) =>
        Ok(await service.GetCategoriesAsync(ct));
}
