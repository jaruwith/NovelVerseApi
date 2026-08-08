using NovelVerse.Application.Common.Exceptions;
using NovelVerse.Application.Common.Pagination;
using NovelVerse.Application.Features.Moderation.Interfaces;
using NovelVerse.Application.Features.Moderation.Requests;
using NovelVerse.Application.Features.Moderation.Responses;
using NovelVerse.Domain.Entities;
using NovelVerse.Domain.Enums;
using NovelVerse.Domain.Exceptions;
using System.Security.Cryptography;
using System.Text;
using NovelVerse.Application.Features.Notifications;

namespace NovelVerse.Application.Features.Moderation.Services;

public sealed class ModerationReportService(
    IModerationRepository repository,
    INotificationOutboxWriter notificationWriter,
    INotificationTelemetry telemetry) : IModerationReportService
{
    public Task<ModerationReportResponse> SubmitAsync(Guid reporterId, CreateModerationReportRequest request, CancellationToken ct) =>
        repository.ExecuteAsync(async token =>
        {
            await repository.RequireActiveActorAsync(reporterId, token);
            if (request.TargetId == Guid.Empty) throw Validation(nameof(request.TargetId), "TargetId is required.");
            if (request.TargetType == ModerationTargetType.Comment)
                throw Validation(nameof(request.TargetType), "Use the Comment report route for COMMENT targets.");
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

    public Task<ModerationReportResponse> SubmitCommentAsync(
        Guid reporterId, Guid commentId, CreateCommentReportRequest request, CancellationToken ct) =>
        repository.ExecuteAsync(async token =>
        {
            if (!request.Reason.HasValue) throw Validation(nameof(request.Reason), "Reason is required.");
            if (request.Comment?.Trim().Length > 1000)
                throw Validation(nameof(request.Comment), "Comment must not exceed 1000 characters.");
            await repository.RequireActiveActorAsync(reporterId, token);
            var comment = await repository.FindReportableCommentAsync(commentId, token)
                ?? throw new NotFoundException("The report target was not found.");
            if (await repository.ActiveDuplicateExistsAsync(
                    reporterId, ModerationTargetType.Comment, commentId, request.Reason.Value, token))
                throw new ConflictException("An active report already exists for this target and reason.");

            var now = DateTimeOffset.UtcNow;
            var report = new ModerationReport(Guid.NewGuid(), reporterId, ModerationTargetType.Comment,
                commentId, request.Reason.Value, request.Comment, now);
            var canonical = $"comment-report-v1\n{comment.Id:D}\n{comment.Body}\n{comment.IsSpoiler}\n" +
                $"{comment.CreatedAt:O}\n{comment.EditedAt:O}\n{request.Reason.Value}";
            var evidence = new CommentReportEvidence(report.Id, comment.Id, comment.Body!, comment.IsSpoiler,
                comment.CreatedAt, comment.EditedAt, now, SHA256.HashData(Encoding.UTF8.GetBytes(canonical)));
            repository.Add(report);
            repository.Add(evidence);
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

    public async Task<ModerationReportDetailResponse> WorkflowAsync(
        Guid moderatorId,
        Guid reportId,
        ModerationWorkflowRequest request,
        CancellationToken ct)
    {
        string? producerOutcome = null;
        try
        {
            var result = await repository.ExecuteAsync(async token =>
            {
                await repository.RequireActiveActorAsync(moderatorId, token);
                Guid? recipientCandidate = null;
                if (request.Status is ModerationReportStatus.Dismissed or ModerationReportStatus.ActionTaken)
                {
                    recipientCandidate = await repository.FindReportRecipientCandidateAsync(reportId, token);
                    await repository.LockNotificationUsersAsync([recipientCandidate], token);
                }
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
                if (request.Status is ModerationReportStatus.Dismissed or ModerationReportStatus.ActionTaken)
                {
                    if (report.ReporterUserId is { } recipientUserId &&
                        recipientCandidate == recipientUserId &&
                        await repository.IsNotificationRecipientEligibleAsync(recipientUserId, token))
                    {
                        var outcome = request.Status == ModerationReportStatus.Dismissed
                            ? NotificationOutcomeCode.Dismissed
                            : NotificationOutcomeCode.ActionTaken;
                        var write = await notificationWriter.AddAsync(
                            new ModerationReportResolvedNotificationEvent(
                                now, recipientUserId, report.Id, report.Version, outcome).ToIntent(),
                            token);
                        producerOutcome = write.Inserted ? "written" : "duplicate_intent";
                    }
                    else producerOutcome = "recipient_ineligible";
                }
                repository.Add(new ModerationAudit(Guid.NewGuid(), moderatorId, action, report.TargetType,
                    report.TargetId, report.Id, report.Reason, request.Note, previous.ToString(),
                    report.Status.ToString(), now, Guid.NewGuid()));
                return Map(report);
            }, ct);
            if (producerOutcome is not null)
                telemetry.RecordProducer(NotificationEventType.ModerationReportResolved, producerOutcome);
            return result;
        }
        catch
        {
            if (request.Status is ModerationReportStatus.Dismissed or ModerationReportStatus.ActionTaken)
                telemetry.RecordProducer(NotificationEventType.ModerationReportResolved, "source_rollback");
            throw;
        }
    }

    private static ModerationReportDetailResponse Map(ModerationReport x) => new(x.Id, x.ReporterUserId,
        x.TargetType, x.TargetId, x.Reason, x.Comment, x.Status, x.AssignedModeratorUserId,
        x.ResolutionNote, x.CreatedAt, x.UpdatedAt, x.ReviewedAt, x.ResolvedAt, null);
    private static ValidationException Validation(string field, string message) =>
        new("Validation failed.", new Dictionary<string, string[]> { [field] = [message] });
}
