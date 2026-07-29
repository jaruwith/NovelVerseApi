using NovelVerse.Application.Common.Exceptions;
using NovelVerse.Application.Common.Pagination;
using NovelVerse.Application.Features.Moderation.Interfaces;
using NovelVerse.Application.Features.Moderation.Requests;
using NovelVerse.Application.Features.Moderation.Responses;
using NovelVerse.Domain.Entities;
using NovelVerse.Domain.Enums;
using NovelVerse.Domain.Exceptions;

namespace NovelVerse.Application.Features.Moderation.Services;

public sealed class ModerationReportService(IModerationRepository repository) : IModerationReportService
{
    public Task<ModerationReportResponse> SubmitAsync(Guid reporterId, CreateModerationReportRequest request, CancellationToken ct) =>
        repository.ExecuteAsync(async token =>
        {
            if (request.TargetId == Guid.Empty) throw Validation(nameof(request.TargetId), "TargetId is required.");
            if (!request.Reason.HasValue) throw Validation(nameof(request.Reason), "Reason is required.");
            if (request.Comment?.Trim().Length > 1000) throw Validation(nameof(request.Comment), "Comment must not exceed 1000 characters.");
            if (request.TargetType == ModerationTargetType.User && request.TargetId == reporterId)
                throw Validation(nameof(request.TargetId), "A user cannot report their own profile.");
            if (!await repository.IsReportableAsync(reporterId, request.TargetType, request.TargetId, token))
                throw new NotFoundException("The report target was not found.");
            if (await repository.ActiveDuplicateExistsAsync(reporterId, request.TargetType, request.TargetId, request.Reason.Value, token))
                throw new ConflictException("An active report already exists for this target and reason.");
            var report = new ModerationReport(Guid.NewGuid(), reporterId, request.TargetType, request.TargetId,
                request.Reason.Value, request.Comment, DateTimeOffset.UtcNow);
            repository.Add(report);
            return new ModerationReportResponse(report.Id, report.Status, report.CreatedAt);
        }, ct);

    public async Task<PagedResponse<ModerationReportDetailResponse>> ListAsync(ModerationQueueRequest request, CancellationToken ct)
    {
        if (request.Page < 1) throw Validation(nameof(request.Page), "Page must be at least 1.");
        if (request.PageSize is < 1 or > 100) throw Validation(nameof(request.PageSize), "PageSize must be between 1 and 100.");
        var sort = request.Sort.Trim().ToUpperInvariant();
        if (sort is not ("NEWEST" or "OLDEST")) throw Validation(nameof(request.Sort), "Sort must be NEWEST or OLDEST.");
        var normalized = request with { Sort = sort };
        var (items, total) = await repository.ListAsync(normalized, ct);
        return PagedResponse<ModerationReportDetailResponse>.Create(items, request.Page, request.PageSize, total);
    }
    public async Task<ModerationReportDetailResponse> GetAsync(Guid reportId, CancellationToken ct) =>
        await repository.GetDetailAsync(reportId, ct) ?? throw new NotFoundException("The moderation report was not found.");

    public Task<ModerationReportDetailResponse> WorkflowAsync(Guid moderatorId, Guid reportId, ModerationWorkflowRequest request, CancellationToken ct) =>
        repository.ExecuteAsync(async token =>
        {
            var report = await repository.FindReportAsync(reportId, token) ?? throw new NotFoundException("The moderation report was not found.");
            var previous = report.Status;
            var now = DateTimeOffset.UtcNow;
            ModerationAuditAction action;
            try
            {
                if (request.Status == ModerationReportStatus.UnderReview)
                {
                    report.StartReview(moderatorId, now); action = ModerationAuditAction.ReportReviewStarted;
                }
                else
                {
                    report.Resolve(moderatorId, request.Status, request.Note, now);
                    action = request.Status == ModerationReportStatus.Dismissed
                        ? ModerationAuditAction.ReportDismissed : ModerationAuditAction.ReportActionTaken;
                }
            }
            catch (ModerationStateConflictException exception) { throw new ConflictException(exception.Message); }
            repository.Add(new ModerationAudit(Guid.NewGuid(), moderatorId, action, report.TargetType,
                report.TargetId, report.Id, report.Reason, request.Note, previous.ToString(),
                report.Status.ToString(), now, Guid.NewGuid()));
            return Map(report);
        }, ct);

    private static ModerationReportDetailResponse Map(ModerationReport x) => new(x.Id, x.ReporterUserId,
        x.TargetType, x.TargetId, x.Reason, x.Comment, x.Status, x.AssignedModeratorUserId,
        x.ResolutionNote, x.CreatedAt, x.UpdatedAt, x.ReviewedAt, x.ResolvedAt);
    private static ValidationException Validation(string field, string message) =>
        new("Validation failed.", new Dictionary<string, string[]> { [field] = [message] });
}
