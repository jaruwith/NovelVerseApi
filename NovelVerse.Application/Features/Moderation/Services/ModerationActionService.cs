using NovelVerse.Application.Common.Exceptions;
using NovelVerse.Application.Features.Moderation.Interfaces;
using NovelVerse.Application.Features.Moderation.Requests;
using NovelVerse.Application.Features.Moderation.Responses;
using NovelVerse.Domain.Entities;
using NovelVerse.Domain.Enums;
using NovelVerse.Domain.Exceptions;

namespace NovelVerse.Application.Features.Moderation.Services;

public sealed class ModerationActionService(IModerationRepository repository) : IModerationActionService
{
    public Task<ModerationActionResponse> HideAsync(Guid moderatorId, ModerationActionRequest request, CancellationToken ct) =>
        Change(moderatorId, request, true, ct);
    public Task<ModerationActionResponse> RestoreAsync(Guid moderatorId, ModerationActionRequest request, CancellationToken ct) =>
        Change(moderatorId, request, false, ct);

    private Task<ModerationActionResponse> Change(Guid moderatorId, ModerationActionRequest request, bool hide, CancellationToken ct) =>
        repository.ExecuteAsync(async token =>
        {
            if (!request.ReasonCode.HasValue)
                throw new ValidationException("Validation failed.",
                    new Dictionary<string, string[]> { [nameof(request.ReasonCode)] = ["ReasonCode is required."] });
            var now = DateTimeOffset.UtcNow; var operationId = Guid.NewGuid();
            ModerationAuditAction action;
            try
            {
                switch (request.TargetType)
                {
                    case ModerationTargetType.Story:
                        var story = await repository.FindStoryAsync(request.TargetId, token) ?? throw new NotFoundException("The moderation target was not found.");
                        if (hide) story.Hide(moderatorId, now); else story.RestoreVisibility(moderatorId, now);
                        action = hide ? ModerationAuditAction.StoryHidden : ModerationAuditAction.StoryRestored;
                        break;
                    case ModerationTargetType.Episode:
                        var episode = await repository.FindEpisodeAsync(request.TargetId, token) ?? throw new NotFoundException("The moderation target was not found.");
                        if (hide) episode.Hide(moderatorId, now); else episode.RestoreVisibility(moderatorId, now);
                        episode.Story.Touch(now);
                        action = hide ? ModerationAuditAction.EpisodeHidden : ModerationAuditAction.EpisodeRestored;
                        break;
                    case ModerationTargetType.User:
                        var profile = await repository.FindProfileAsync(request.TargetId, token) ?? throw new NotFoundException("The moderation target was not found.");
                        if (hide) profile.Hide(moderatorId, now); else profile.Restore(moderatorId, now);
                        action = hide ? ModerationAuditAction.UserProfileHidden : ModerationAuditAction.UserProfileRestored;
                        break;
                    default: throw new NotFoundException("The moderation target was not found.");
                }
            }
            catch (ModerationStateConflictException exception) { throw new ConflictException(exception.Message); }
            ModerationReport? report = null;
            if (request.ReportId.HasValue)
            {
                report = await repository.FindReportAsync(request.ReportId.Value, token) ?? throw new NotFoundException("The moderation report was not found.");
                if (report.TargetType != request.TargetType || report.TargetId != request.TargetId)
                    throw new ConflictException("The report does not belong to the moderation target.");
                if (hide)
                {
                    var previousReportStatus = report.Status;
                    try { report.Resolve(moderatorId, ModerationReportStatus.ActionTaken, request.Note, now); }
                    catch (ModerationStateConflictException exception) { throw new ConflictException(exception.Message); }
                    repository.Add(new ModerationAudit(Guid.NewGuid(), moderatorId,
                        ModerationAuditAction.ReportActionTaken, report.TargetType, report.TargetId,
                        report.Id, report.Reason, request.Note, previousReportStatus.ToString(),
                        ModerationReportStatus.ActionTaken.ToString(), now, Guid.NewGuid()));
                }
            }
            repository.Add(new ModerationAudit(Guid.NewGuid(), moderatorId, action, request.TargetType,
                request.TargetId, request.ReportId, request.ReasonCode.Value, request.Note,
                hide ? "VISIBLE" : "HIDDEN", hide ? "HIDDEN" : "VISIBLE", now, operationId));
            return new ModerationActionResponse(request.TargetType, request.TargetId,
                hide ? ModerationVisibility.Hidden : ModerationVisibility.Visible, now, operationId);
        }, ct);
}
