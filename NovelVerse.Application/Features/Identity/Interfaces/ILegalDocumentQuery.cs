using NovelVerse.Domain.Entities;

namespace NovelVerse.Application.Features.Identity.Interfaces;

public interface ILegalDocumentQuery
{
    Task<IReadOnlyCollection<LegalDocument>> GetCurrentActiveAsync(CancellationToken cancellationToken);
    Task<IReadOnlyCollection<LegalDocument>> GetActiveByIdsAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken);
}
