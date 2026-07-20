using Microsoft.EntityFrameworkCore;
using NovelVerse.Application.Features.Identity.Interfaces;
using NovelVerse.Domain.Entities;
using NovelVerse.Infrastructure.Persistence;

namespace NovelVerse.Infrastructure.Queries;

public sealed class UserLegalAcceptanceQuery(NovelVerseDbContext dbContext) : IUserLegalAcceptanceQuery
{
    public async Task<IReadOnlyCollection<Guid>> GetAcceptedDocumentIdsAsync(Guid userId, CancellationToken ct) =>
        await dbContext.UserLegalAcceptances.Where(x => x.UserId == userId).Select(x => x.LegalDocumentId).ToArrayAsync(ct);
    public void Add(UserLegalAcceptance acceptance) => dbContext.UserLegalAcceptances.Add(acceptance);
}
