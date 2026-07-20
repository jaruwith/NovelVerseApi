using Microsoft.EntityFrameworkCore;
using NovelVerse.Application.Features.Identity.Interfaces;
using NovelVerse.Domain.Entities;
using NovelVerse.Infrastructure.Persistence;

namespace NovelVerse.Infrastructure.Queries;

public sealed class LegalDocumentQuery(NovelVerseDbContext dbContext) : ILegalDocumentQuery
{
    public async Task<IReadOnlyCollection<LegalDocument>> GetCurrentActiveAsync(CancellationToken ct) =>
        await dbContext.LegalDocuments.Where(x => x.IsActive && x.EffectiveAt <= DateTimeOffset.UtcNow).OrderBy(x => x.DocumentType).ToArrayAsync(ct);
    public async Task<IReadOnlyCollection<LegalDocument>> GetActiveByIdsAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct) =>
        await dbContext.LegalDocuments.Where(x => ids.Contains(x.Id) && x.IsActive && x.EffectiveAt <= DateTimeOffset.UtcNow).ToArrayAsync(ct);
}
