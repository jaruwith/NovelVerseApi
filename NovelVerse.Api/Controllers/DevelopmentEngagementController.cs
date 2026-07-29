using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using NovelVerse.Api.Configuration;
using NovelVerse.Infrastructure.Persistence;

namespace NovelVerse.Api.Controllers;

[DevelopmentOnlyController]
[ApiController]
[Tags("Development Engagement")]
[Route(ApiRoutes.Base + "/dev/engagement")]
public sealed class DevelopmentEngagementController(NovelVerseDbContext db, TimeProvider timeProvider) : ControllerBase
{
    public sealed record AdvanceRequest(int Seconds);
    public sealed record VerificationResponse(
        Guid SessionId, string ViewerKind, bool UserLinked, bool AnonymousLinked,
        int FactCount, int AcceptedActiveSeconds, bool Qualified, bool Completed);

    [HttpPost("sessions/{sessionId:guid}/advance")]
    [EndpointSummary("Development-only engagement clock acceleration")]
    public async Task<IActionResult> Advance(Guid sessionId, AdvanceRequest request, CancellationToken ct)
    {
        if (request.Seconds is < 1 or > 35) return BadRequest(new ValidationProblemDetails(
            new Dictionary<string, string[]> { ["seconds"] = ["Seconds must be between 1 and 35."] }));
        var changed = await db.EngagementSessions
            .Where(x => x.Id == sessionId)
            .ExecuteUpdateAsync(x => x.SetProperty(s => s.LastActivityAt,
                timeProvider.GetUtcNow().AddSeconds(-request.Seconds)), ct);
        return changed == 0 ? NotFound() : NoContent();
    }

    [HttpGet("sessions/{sessionId:guid}/verification")]
    [EndpointSummary("Development-only non-identifying engagement verification")]
    public async Task<ActionResult<VerificationResponse>> Verify(Guid sessionId, CancellationToken ct)
    {
        var value = await db.EngagementSessions.AsNoTracking()
            .Where(x => x.Id == sessionId)
            .Select(x => new VerificationResponse(
                x.Id, x.ViewerKind.ToString().ToUpperInvariant(), x.UserId != null,
                x.AnonymousViewerDigest != null, db.EngagementActivityFacts.Count(f => f.SessionId == x.Id),
                x.AcceptedActiveSeconds, x.QualifiedAt != null, x.CompletedAt != null))
            .SingleOrDefaultAsync(ct);
        return value is null ? NotFound() : Ok(value);
    }
}
