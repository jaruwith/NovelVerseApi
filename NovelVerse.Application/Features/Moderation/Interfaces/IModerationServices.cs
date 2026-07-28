using NovelVerse.Application.Common.Pagination;
using NovelVerse.Application.Features.Moderation.Requests;
using NovelVerse.Application.Features.Moderation.Responses;
using NovelVerse.Domain.Entities;
using NovelVerse.Domain.Enums;

namespace NovelVerse.Application.Features.Moderation.Interfaces;

public interface IModerationReportService
{
    Task<ModerationReportResponse> SubmitAsync(Guid reporterId, CreateModerationReportRequest request, CancellationToken ct);
    Task<PagedResponse<ModerationReportDetailResponse>> ListAsync(ModerationQueueRequest request, CancellationToken ct);
    Task<ModerationReportDetailResponse> GetAsync(Guid reportId, CancellationToken ct);
    Task<ModerationReportDetailResponse> WorkflowAsync(Guid moderatorId, Guid reportId, ModerationWorkflowRequest request, CancellationToken ct);
}
public interface IModerationActionService
{
    Task<ModerationActionResponse> HideAsync(Guid moderatorId, ModerationActionRequest request, CancellationToken ct);
    Task<ModerationActionResponse> RestoreAsync(Guid moderatorId, ModerationActionRequest request, CancellationToken ct);
}
public interface IModerationRepository
{
    Task<T> ExecuteAsync<T>(Func<CancellationToken, Task<T>> operation, CancellationToken ct);
    Task<bool> IsReportableAsync(Guid reporterId, ModerationTargetType type, Guid id, CancellationToken ct);
    Task<bool> ActiveDuplicateExistsAsync(Guid reporterId, ModerationTargetType type, Guid id, ModerationReason reason, CancellationToken ct);
    void Add(ModerationReport report);
    void Add(ModerationAudit audit);
    Task<ModerationReport?> FindReportAsync(Guid id, CancellationToken ct);
    Task<(IReadOnlyCollection<ModerationReportDetailResponse> Items, long Total)> ListAsync(ModerationQueueRequest request, CancellationToken ct);
    Task<ModerationReportDetailResponse?> GetDetailAsync(Guid id, CancellationToken ct);
    Task<NovelVerse.Domain.Entities.Story?> FindStoryAsync(Guid id, CancellationToken ct);
    Task<NovelVerse.Domain.Entities.Episode?> FindEpisodeAsync(Guid id, CancellationToken ct);
    Task<UserProfile?> FindProfileAsync(Guid userId, CancellationToken ct);
}
