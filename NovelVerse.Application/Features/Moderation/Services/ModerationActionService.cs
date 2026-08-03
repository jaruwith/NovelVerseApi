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
            var rawNow = DateTimeOffset.UtcNow;
            var now = rawNow.AddTicks(-(rawNow.Ticks % 10));
            var operationId = request.OperationId ?? Guid.NewGuid();
            if (operationId == Guid.Empty)
                throw new ValidationException("Validation failed.",
                    new Dictionary<string, string[]> { [nameof(request.OperationId)] = ["OperationId must not be empty."] });
            var replay = await repository.FindAuditByOperationAsync(operationId, token);
            if (replay is not null)
            {
                if (replay.ModeratorUserId != moderatorId ||
                    replay.TargetType != request.TargetType || replay.TargetId != request.TargetId ||
                    replay.Action != ExpectedAction(request.TargetType, hide) ||
                    replay.ReportId != request.ReportId || replay.ReasonCode != request.ReasonCode ||
                    replay.Note != NormalizeNote(request.Note))
                    throw new ConflictException("OperationId was already used for a different moderation action.");
                return new ModerationActionResponse(request.TargetType, request.TargetId,
                    hide ? ModerationVisibility.Hidden : ModerationVisibility.Visible,
                    replay.CreatedAt, replay.OperationId);
            }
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
                    case ModerationTargetType.Comment:
                        var comment = await repository.FindCommentAsync(request.TargetId, token)
                            ?? throw new NotFoundException("The moderation target was not found.");
                        if (hide) comment.Hide(moderatorId, now); else comment.RestoreVisibility(moderatorId, now);
                        action = hide ? ModerationAuditAction.CommentHidden : ModerationAuditAction.CommentRestored;
                        break;
                    default: throw new NotFoundException("The moderation target was not found.");
                }
            }
            catch (Exception exception) when (exception is ModerationStateConflictException or CommentStateConflictException)
            { throw new ConflictException(exception.Message); }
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

    private static ModerationAuditAction ExpectedAction(ModerationTargetType type, bool hide) => (type, hide) switch
    {
        (ModerationTargetType.Story, true) => ModerationAuditAction.StoryHidden,
        (ModerationTargetType.Story, false) => ModerationAuditAction.StoryRestored,
        (ModerationTargetType.Episode, true) => ModerationAuditAction.EpisodeHidden,
        (ModerationTargetType.Episode, false) => ModerationAuditAction.EpisodeRestored,
        (ModerationTargetType.User, true) => ModerationAuditAction.UserProfileHidden,
        (ModerationTargetType.User, false) => ModerationAuditAction.UserProfileRestored,
        (ModerationTargetType.Comment, true) => ModerationAuditAction.CommentHidden,
        (ModerationTargetType.Comment, false) => ModerationAuditAction.CommentRestored,
        _ => throw new NotFoundException("The moderation target was not found.")
    };

    private static string? NormalizeNote(string? note) =>
        string.IsNullOrWhiteSpace(note) ? null : note.Trim();
}
