using NovelVerse.Application.Features.Identity.Requests;
using NovelVerse.Application.Features.Identity.Responses;

namespace NovelVerse.Application.Features.Identity.Interfaces;

public interface ILegalDocumentService
{
    Task<IReadOnlyCollection<LegalDocumentResponse>> GetCurrentAsync(CancellationToken cancellationToken);
    Task<LegalAcceptanceResponse> AcceptAsync(Guid userId, AcceptLegalDocumentsRequest request, CancellationToken cancellationToken);
}
