using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc;
using NovelVerse.Api.Configuration;
using NovelVerse.Api.Extensions;
using NovelVerse.Application.Features.Engagement;
using Microsoft.AspNetCore.RateLimiting;

namespace NovelVerse.Api.Controllers;

[ApiController]
[Route(ApiRoutes.Base + "/engagement/sessions")]
public sealed class EngagementController(IEngagementService service, IDataProtectionProvider protection, IWebHostEnvironment environment, TimeProvider timeProvider) : ControllerBase
{
    private const string CookieName = "nv_engagement";
    private readonly IDataProtector _protector = protection.CreateProtector("NovelVerse.Engagement.AnonymousViewer.v1");

    [HttpPost]
    [EnableRateLimiting("engagement-start")]
    [ProducesResponseType<EngagementSessionResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    public async Task<ActionResult<EngagementSessionResponse>> Start(StartEngagementSessionRequest request, CancellationToken ct)
    {
        var viewer = ResolveViewer(createAnonymous: true);
        return Ok(await service.StartAsync(viewer, request, ct));
    }

    [HttpPost("{sessionId:guid}/activity")]
    [EnableRateLimiting("engagement-activity")]
    [ProducesResponseType<EngagementActivityResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    public async Task<ActionResult<EngagementActivityResponse>> Activity(Guid sessionId, EngagementActivityRequest request, CancellationToken ct) =>
        Ok(await service.ActivityAsync(ResolveViewer(createAnonymous: false), sessionId, request, ct));

    [HttpPost("{sessionId:guid}/end")]
    [EnableRateLimiting("engagement-activity")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> End(Guid sessionId, CancellationToken ct)
    {
        await service.EndAsync(ResolveViewer(createAnonymous: false), sessionId, ct);
        return NoContent();
    }

    private EngagementViewer ResolveViewer(bool createAnonymous)
    {
        if (User.Identity?.IsAuthenticated == true) return new(User.GetUserId(), null);
        if (Request.Cookies.TryGetValue(CookieName, out var protectedToken))
        {
            try { return new(null, _protector.Unprotect(protectedToken)); }
            catch (CryptographicException) { /* replace tampered credential on a start only */ }
        }
        if (!createAnonymous) return new(null, null);
        var token = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        Response.Cookies.Append(CookieName, _protector.Protect(token), new CookieOptions
        {
            HttpOnly = true, Secure = !environment.IsDevelopment(), SameSite = SameSiteMode.Lax,
            Path = "/", MaxAge = TimeSpan.FromDays(30), Expires = timeProvider.GetUtcNow().AddDays(30),
            IsEssential = true
        });
        return new(null, token);
    }
}
