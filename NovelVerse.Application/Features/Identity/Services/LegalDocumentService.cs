using NovelVerse.Application.Common.Exceptions;
using NovelVerse.Application.Features.Identity.Interfaces;
using NovelVerse.Application.Features.Identity.Requests;
using NovelVerse.Application.Features.Identity.Responses;
using NovelVerse.Domain.Entities;
using NovelVerse.Domain.Enums;

namespace NovelVerse.Application.Features.Identity.Services;

public sealed class LegalDocumentService(
    ILegalDocumentQuery legalDocumentQuery,
    IUserLegalAcceptanceQuery acceptanceQuery,
    IUserQuery userQuery,
    IIdentityUnitOfWork unitOfWork) : ILegalDocumentService
{
    public async Task<IReadOnlyCollection<LegalDocumentResponse>> GetCurrentAsync(CancellationToken cancellationToken)
    {
        var documents = await legalDocumentQuery.GetCurrentActiveAsync(cancellationToken);
        return documents.Select(ToResponse).ToArray();
    }

    public Task<LegalAcceptanceResponse> AcceptAsync(
        Guid userId,
        AcceptLegalDocumentsRequest request,
        CancellationToken cancellationToken)
    {
        if (request.LegalDocumentIds.Count == 0 || request.LegalDocumentIds.Count != request.LegalDocumentIds.Distinct().Count())
            throw new ValidationException("LegalDocumentIds must contain one or more unique document identifiers.");

        return unitOfWork.ExecuteAsync(async ct =>
        {
            var user = await userQuery.FindAsync(userId, ct) ?? throw new NotFoundException("The current user was not found.");
            var documents = await legalDocumentQuery.GetActiveByIdsAsync(request.LegalDocumentIds, ct);
            if (documents.Count != request.LegalDocumentIds.Count)
                throw new ValidationException("All accepted legal documents must be current and active.");

            var alreadyAccepted = await acceptanceQuery.GetAcceptedDocumentIdsAsync(userId, ct);
            if (request.LegalDocumentIds.Any(alreadyAccepted.Contains))
                throw new ConflictException("One or more legal documents have already been accepted.");

            var now = DateTimeOffset.UtcNow;
            foreach (var document in documents)
            {
                acceptanceQuery.Add(new UserLegalAcceptance(Guid.NewGuid(), userId, document.Id,
                    document.Version, now, request.AcceptanceSource));
            }

            var current = await legalDocumentQuery.GetCurrentActiveAsync(ct);
            var acceptedAfter = alreadyAccepted.Concat(request.LegalDocumentIds).ToHashSet();
            var requiredForActivation = current.Where(document => document.IsRequired &&
                document.DocumentType is LegalDocumentType.TermsOfService or LegalDocumentType.PrivacyNotice);
            if (requiredForActivation.All(document => acceptedAfter.Contains(document.Id))) user.Activate(now);

            return new LegalAcceptanceResponse(user.Id, user.Status, request.LegalDocumentIds);
        }, cancellationToken);
    }

    private static LegalDocumentResponse ToResponse(LegalDocument document) => new(
        document.Id, document.DocumentType, document.Version, document.Title, document.Content,
        document.IsRequired, document.EffectiveAt);
}
