using NovelVerse.Domain.Entities;

namespace NovelVerse.Application.Features.Identity.Interfaces;

public interface IUserLegalAcceptanceQuery
{
    Task<IReadOnlyCollection<Guid>> GetAcceptedDocumentIdsAsync(Guid userId, CancellationToken cancellationToken);
    void Add(UserLegalAcceptance acceptance);
}
