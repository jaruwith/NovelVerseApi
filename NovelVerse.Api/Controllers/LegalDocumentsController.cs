using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using NovelVerse.Api.Configuration;
using NovelVerse.Application.Features.Identity.Interfaces;
using NovelVerse.Application.Features.Identity.Responses;

namespace NovelVerse.Api.Controllers;

[ApiController]
[Authorize]
[Route(ApiRoutes.Base + "/legal-documents")]
public sealed class LegalDocumentsController(ILegalDocumentService service) : ControllerBase
{
    [HttpGet("current")]
    public async Task<ActionResult<IReadOnlyCollection<LegalDocumentResponse>>> Current(CancellationToken cancellationToken) =>
        Ok(await service.GetCurrentAsync(cancellationToken));
}
