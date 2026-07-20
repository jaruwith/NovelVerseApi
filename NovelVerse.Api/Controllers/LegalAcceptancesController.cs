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
[Route(ApiRoutes.Base + "/legal-acceptances")]
public sealed class LegalAcceptancesController(ILegalDocumentService service) : ControllerBase
{
    [HttpPost]
    public async Task<ActionResult<LegalAcceptanceResponse>> Accept(
        AcceptLegalDocumentsRequest request,
        CancellationToken cancellationToken) =>
        Ok(await service.AcceptAsync(User.GetUserId(), request, cancellationToken));
}
