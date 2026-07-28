using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NovelVerse.Api.Tests.Identity;
using NovelVerse.Application.Common.Pagination;
using NovelVerse.Application.Features.Identity.Interfaces;
using NovelVerse.Application.Features.Identity.Requests;
using NovelVerse.Application.Features.Episode.Responses;
using NovelVerse.Application.Features.Moderation.Requests;
using NovelVerse.Application.Features.Moderation.Responses;
using NovelVerse.Application.Features.ReaderState;
using NovelVerse.Application.Features.Story.Responses;
using NovelVerse.Domain.Entities;
using NovelVerse.Domain.Enums;
using NovelVerse.Infrastructure.Persistence;

namespace NovelVerse.Api.Tests.Moderation;

public sealed class ModerationApiIntegrationTests(PostgreSqlIdentityFixture fixture)
    : IClassFixture<PostgreSqlIdentityFixture>
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseUpper) }
    };

    [Fact]
    public async Task Reporting_EnforcesAuthenticationValidationTargetsAndActiveDuplicateRule()
    {
        var creator = await User("report-creator");
        var reporter = await User("report-reader");
        var (story, episode, _) = await PublishedStory(creator.UserId, "Report Matrix", 1);
        var anonymous = fixture.RequireFactory().CreateClient();

        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PostAsJsonAsync(
            "/api/v1/moderation/reports", Report(ModerationTargetType.Story, story.Id), Json)).StatusCode);

        var storyReport = await Submit(reporter.Client, Report(ModerationTargetType.Story, story.Id));
        Assert.Equal(ModerationReportStatus.Open, storyReport.Status);
        Assert.Equal(HttpStatusCode.Conflict, (await reporter.Client.PostAsJsonAsync(
            "/api/v1/moderation/reports", Report(ModerationTargetType.Story, story.Id), Json)).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await reporter.Client.PostAsJsonAsync(
            "/api/v1/moderation/reports", Report(ModerationTargetType.Story, story.Id, ModerationReason.Privacy), Json)).StatusCode);
        using var forged = await reporter.Client.PostAsJsonAsync("/api/v1/moderation/reports", new
        {
            targetType = "STORY", targetId = story.Id, reason = "HATE",
            reporterUserId = creator.UserId, role = "MODERATOR", status = "ACTION_TAKEN"
        }, Json);
        Assert.Equal(HttpStatusCode.Created, forged.StatusCode);
        var forgedId = (await forged.Content.ReadFromJsonAsync<ModerationReportResponse>(Json))!.Id;
        Assert.Equal(HttpStatusCode.Created, (await reporter.Client.PostAsJsonAsync(
            "/api/v1/moderation/reports", Report(ModerationTargetType.Episode, episode.Id), Json)).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await reporter.Client.PostAsJsonAsync(
            "/api/v1/moderation/reports", Report(ModerationTargetType.User, creator.UserId), Json)).StatusCode);

        Assert.Equal(HttpStatusCode.NotFound, (await reporter.Client.PostAsJsonAsync(
            "/api/v1/moderation/reports", Report(ModerationTargetType.Story, Guid.NewGuid()), Json)).StatusCode);
        var privateStory = await DraftStory(creator.UserId, "Private Target");
        Assert.Equal(HttpStatusCode.NotFound, (await reporter.Client.PostAsJsonAsync(
            "/api/v1/moderation/reports", Report(ModerationTargetType.Story, privateStory.Id), Json)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await reporter.Client.PostAsJsonAsync(
            "/api/v1/moderation/reports", new { targetType = "ALIEN", targetId = story.Id, reason = "SPAM" }, Json)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await reporter.Client.PostAsJsonAsync(
            "/api/v1/moderation/reports", new { targetType = "STORY", targetId = story.Id, reason = "INVALID" }, Json)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await reporter.Client.PostAsJsonAsync(
            "/api/v1/moderation/reports", new { targetType = "STORY", targetId = story.Id, comment = "missing reason" }, Json)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await reporter.Client.PostAsJsonAsync(
            "/api/v1/moderation/reports", Report(ModerationTargetType.Episode, episode.Id,
                ModerationReason.Other, new string('x', 1001)), Json)).StatusCode);

        var trimmed = await Submit(reporter.Client, Report(
            ModerationTargetType.Episode, episode.Id, ModerationReason.Copyright, "  plain comment  "));
        await using var scope = fixture.RequireFactory().Services.CreateAsyncScope();
        var persisted = await scope.ServiceProvider.GetRequiredService<NovelVerseDbContext>()
            .ModerationReports.AsNoTracking().SingleAsync(x => x.Id == trimmed.Id);
        Assert.Equal("plain comment", persisted.Comment);
        Assert.Equal(reporter.UserId, await scope.ServiceProvider.GetRequiredService<NovelVerseDbContext>()
            .ModerationReports.Where(x => x.Id == forgedId).Select(x => x.ReporterUserId).SingleAsync());
    }

    [Fact]
    public async Task ModeratorPolicyAndWorkflow_EnforceRolesTransitionsAuditsAndConcurrentResolution()
    {
        var creator = await User("workflow-creator");
        var reporter = await User("workflow-reader");
        var moderator = await User("workflow-moderator", UserRole.Moderator);
        var (story, _, _) = await PublishedStory(creator.UserId, "Workflow Matrix", 1);
        var report = await Submit(reporter.Client, Report(ModerationTargetType.Story, story.Id));

        Assert.Equal(HttpStatusCode.Forbidden, (await reporter.Client.GetAsync("/api/v1/moderation/reports")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await reporter.Client.GetAsync($"/api/v1/moderation/reports/{report.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await reporter.Client.PatchAsJsonAsync(
            $"/api/v1/moderation/reports/{report.Id}/workflow",
            new ModerationWorkflowRequest(ModerationReportStatus.UnderReview, null), Json)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await reporter.Client.PostAsJsonAsync(
            "/api/v1/moderation/actions/hide", Action(story.Id), Json)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await reporter.Client.PostAsJsonAsync(
            "/api/v1/moderation/actions/restore", Action(story.Id), Json)).StatusCode);

        var queue = await moderator.Client.GetFromJsonAsync<PagedResponse<ModerationReportDetailResponse>>(
            "/api/v1/moderation/reports?status=OPEN&targetType=STORY&reason=SPAM&sort=OLDEST", Json);
        Assert.Contains(queue!.Items, x => x.Id == report.Id);
        var detail = await moderator.Client.GetFromJsonAsync<ModerationReportDetailResponse>(
            $"/api/v1/moderation/reports/{report.Id}", Json);
        Assert.Equal(reporter.UserId, detail!.ReporterUserId);

        var reviewed = await Workflow(moderator.Client, report.Id, ModerationReportStatus.UnderReview);
        Assert.Equal(moderator.UserId, reviewed.AssignedModeratorUserId);
        Assert.NotNull(reviewed.ReviewedAt);
        Assert.Null(reviewed.ResolvedAt);
        var dismissed = await Workflow(moderator.Client, report.Id, ModerationReportStatus.Dismissed, "  dismissed  ");
        Assert.NotNull(dismissed.ResolvedAt);
        Assert.Equal("dismissed", dismissed.ResolutionNote);
        Assert.Equal(HttpStatusCode.Conflict, (await moderator.Client.PatchAsJsonAsync(
            $"/api/v1/moderation/reports/{report.Id}/workflow",
            new ModerationWorkflowRequest(ModerationReportStatus.ActionTaken, null), Json)).StatusCode);

        var reopened = await Submit(reporter.Client, Report(ModerationTargetType.Story, story.Id));
        var competitor = await User("workflow-moderator-two", UserRole.Moderator);
        var attempts = await Task.WhenAll(
            moderator.Client.PatchAsJsonAsync($"/api/v1/moderation/reports/{reopened.Id}/workflow",
                new ModerationWorkflowRequest(ModerationReportStatus.Dismissed, null), Json),
            competitor.Client.PatchAsJsonAsync($"/api/v1/moderation/reports/{reopened.Id}/workflow",
                new ModerationWorkflowRequest(ModerationReportStatus.ActionTaken, null), Json));
        Assert.Equal(1, attempts.Count(x => x.StatusCode == HttpStatusCode.OK));
        Assert.Equal(1, attempts.Count(x => x.StatusCode == HttpStatusCode.Conflict));

        await using var scope = fixture.RequireFactory().Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<NovelVerseDbContext>();
        Assert.Contains(await db.ModerationAudits.AsNoTracking().Where(x => x.ReportId == report.Id).ToListAsync(),
            x => x.Action == ModerationAuditAction.ReportReviewStarted);
        Assert.Contains(await db.ModerationAudits.AsNoTracking().Where(x => x.ReportId == report.Id).ToListAsync(),
            x => x.Action == ModerationAuditAction.ReportDismissed);
    }

    [Fact]
    public async Task StoryAndEpisodeActions_ConcealPublicSurfacesPreserveReaderStateAndWriteAtomicAudits()
    {
        var creator = await User("action-creator");
        var reader = await User("action-reader");
        var moderator = await User("action-moderator", UserRole.Moderator);
        var (story, latest, first) = await PublishedStory(creator.UserId, "Conceal Matrix", 2);
        await reader.Client.PostAsync($"/api/v1/me/library/stories/{story.Id}", null);
        await reader.Client.PutAsJsonAsync("/api/v1/me/reading-progress",
            new UpsertReadingProgressRequest(story.Id, latest.Id), Json);
        var publicClient = fixture.RequireFactory().CreateClient();
        var detailPath = $"/api/v1/stories/{creator.CreatorSlug}/{story.Slug}";
        var readerPath = $"{detailPath}/episodes/{latest.Slug}/content";

        var beforeStory = story.UpdatedAt;
        Assert.Equal(HttpStatusCode.OK, (await moderator.Client.PostAsJsonAsync(
            "/api/v1/moderation/actions/hide", Action(story.Id), Json)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await moderator.Client.PostAsJsonAsync(
            "/api/v1/moderation/actions/hide", Action(story.Id), Json)).StatusCode);
        Assert.DoesNotContain((await Stories()).Items, x => x.Id == story.Id);
        Assert.DoesNotContain((await Stories($"q={Uri.EscapeDataString(story.Title)}")).Items, x => x.Id == story.Id);
        Assert.Equal(HttpStatusCode.NotFound, (await publicClient.GetAsync(detailPath)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await publicClient.GetAsync(readerPath)).StatusCode);

        var library = await reader.Client.GetFromJsonAsync<PagedResponse<LibraryStoryResponse>>(
            "/api/v1/me/library", Json);
        var unavailable = library!.Items.Single(x => x.StoryId == story.Id);
        Assert.False(unavailable.IsAvailable);
        Assert.Equal("CONTENT_UNAVAILABLE", unavailable.UnavailableReason);
        Assert.DoesNotContain("moderator", JsonSerializer.Serialize(unavailable, Json), StringComparison.OrdinalIgnoreCase);
        var progress = await reader.Client.GetFromJsonAsync<PagedResponse<ReadingProgressResponse>>(
            "/api/v1/me/reading-progress", Json);
        Assert.DoesNotContain(progress!.Items, x => x.StoryId == story.Id);

        Assert.Equal(HttpStatusCode.OK, (await moderator.Client.PostAsJsonAsync(
            "/api/v1/moderation/actions/restore", Action(story.Id), Json)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await moderator.Client.PostAsJsonAsync(
            "/api/v1/moderation/actions/restore", Action(story.Id), Json)).StatusCode);
        Assert.Contains((await Stories()).Items, x => x.Id == story.Id);
        Assert.Equal(HttpStatusCode.OK, (await publicClient.GetAsync(detailPath)).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await moderator.Client.PostAsJsonAsync(
            "/api/v1/moderation/actions/hide", Action(latest.Id, ModerationTargetType.Episode), Json)).StatusCode);
        var storyAfterEpisodeHide = (await Stories()).Items.Single(x => x.Id == story.Id);
        Assert.Equal(1, storyAfterEpisodeHide.PublishedEpisodeCount);
        Assert.Equal(first.Id, storyAfterEpisodeHide.LatestPublishedEpisodeId);
        Assert.Equal(HttpStatusCode.NotFound, (await publicClient.GetAsync(readerPath)).StatusCode);
        Assert.DoesNotContain((await publicClient.GetFromJsonAsync<PagedResponse<PublicEpisodeResponse>>(
            $"{detailPath}/episodes", Json))!.Items, x => x.Id == latest.Id);

        Assert.Equal(HttpStatusCode.OK, (await moderator.Client.PostAsJsonAsync(
            "/api/v1/moderation/actions/hide", Action(first.Id, ModerationTargetType.Episode), Json)).StatusCode);
        Assert.DoesNotContain((await Stories()).Items, x => x.Id == story.Id);
        Assert.Equal(HttpStatusCode.OK, (await moderator.Client.PostAsJsonAsync(
            "/api/v1/moderation/actions/restore", Action(first.Id, ModerationTargetType.Episode), Json)).StatusCode);
        Assert.Contains((await Stories()).Items, x => x.Id == story.Id);
        Assert.Equal(HttpStatusCode.OK, (await moderator.Client.PostAsJsonAsync(
            "/api/v1/moderation/actions/restore", Action(latest.Id, ModerationTargetType.Episode), Json)).StatusCode);

        await using var scope = fixture.RequireFactory().Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<NovelVerseDbContext>();
        Assert.True(await db.StoryBookmarks.AnyAsync(x => x.UserId == reader.UserId && x.StoryId == story.Id));
        Assert.True(await db.ReadingProgress.AnyAsync(x => x.UserId == reader.UserId && x.StoryId == story.Id));
        var refreshed = await db.Stories.AsNoTracking().SingleAsync(x => x.Id == story.Id);
        Assert.True(refreshed.UpdatedAt > beforeStory);
        var audits = await db.ModerationAudits.AsNoTracking()
            .Where(x => x.TargetId == story.Id || x.TargetId == first.Id || x.TargetId == latest.Id).ToListAsync();
        Assert.Contains(audits, x => x.Action == ModerationAuditAction.StoryHidden);
        Assert.Contains(audits, x => x.Action == ModerationAuditAction.StoryRestored);
        Assert.Contains(audits, x => x.Action == ModerationAuditAction.EpisodeHidden);
        Assert.Contains(audits, x => x.Action == ModerationAuditAction.EpisodeRestored);
        Assert.DoesNotContain(audits, x => (x.Note ?? "").Contains("Bearer ", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Workflow_AllDocumentedTransitionsCommitCorrectTerminalState()
    {
        var creator = await User("transition-creator");
        var reporter = await User("transition-reader");
        var moderator = await User("transition-moderator", UserRole.Moderator);
        var (story, episode, _) = await PublishedStory(creator.UserId, "Transition Matrix", 1);

        var openDismiss = await Submit(reporter.Client,
            Report(ModerationTargetType.Story, story.Id, ModerationReason.Harassment));
        Assert.Equal(ModerationReportStatus.Dismissed,
            (await Workflow(moderator.Client, openDismiss.Id, ModerationReportStatus.Dismissed)).Status);

        var underAction = await Submit(reporter.Client,
            Report(ModerationTargetType.Episode, episode.Id, ModerationReason.Violence));
        await Workflow(moderator.Client, underAction.Id, ModerationReportStatus.UnderReview);
        Assert.Equal(HttpStatusCode.OK, (await moderator.Client.PostAsJsonAsync(
            "/api/v1/moderation/actions/hide",
            new ModerationActionRequest(ModerationTargetType.Episode, episode.Id,
                underAction.Id, ModerationReason.Violence, "action taken"), Json)).StatusCode);

        var openActionStory = await DraftStory(creator.UserId, "Second transition target");
        await using (var scope = fixture.RequireFactory().Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<NovelVerseDbContext>();
            var now = DateTimeOffset.UtcNow;
            await db.Stories.Where(x => x.Id == openActionStory.Id).ExecuteUpdateAsync(x => x
                .SetProperty(s => s.Status, StoryStatus.Published)
                .SetProperty(s => s.Visibility, StoryVisibility.Public)
                .SetProperty(s => s.PublishedAt, now));
            var qualifying = new NovelVerse.Domain.Entities.Episode(Guid.NewGuid(), openActionStory.Id,
                "Qualifying", $"qualifying-{Guid.NewGuid():N}", 1, 1, EpisodeVisibility.Public, null, now);
            qualifying.Publish(now); db.Episodes.Add(qualifying); await db.SaveChangesAsync();
        }
        var openAction = await Submit(reporter.Client,
            Report(ModerationTargetType.Story, openActionStory.Id, ModerationReason.Copyright));
        Assert.Equal(HttpStatusCode.OK, (await moderator.Client.PostAsJsonAsync(
            "/api/v1/moderation/actions/hide",
            new ModerationActionRequest(ModerationTargetType.Story, openActionStory.Id,
                openAction.Id, ModerationReason.Copyright, "open action"), Json)).StatusCode);

        await using var verifyScope = fixture.RequireFactory().Services.CreateAsyncScope();
        var verify = verifyScope.ServiceProvider.GetRequiredService<NovelVerseDbContext>();
        Assert.Equal(ModerationReportStatus.ActionTaken,
            (await verify.ModerationReports.AsNoTracking().SingleAsync(x => x.Id == underAction.Id)).Status);
        Assert.Equal(ModerationReportStatus.ActionTaken,
            (await verify.ModerationReports.AsNoTracking().SingleAsync(x => x.Id == openAction.Id)).Status);
    }

    [Fact]
    public async Task ConcurrentDuplicateAndHide_CommitExactlyOneStateChangeAndNoFalseAudit()
    {
        var creator = await User("race-creator");
        var reporter = await User("race-reader");
        var moderator = await User("race-moderator", UserRole.Moderator);
        var secondModerator = await User("race-moderator-two", UserRole.Moderator);
        var (story, _, _) = await PublishedStory(creator.UserId, "Race Matrix", 1);

        var duplicateAttempts = await Task.WhenAll(
            reporter.Client.PostAsJsonAsync("/api/v1/moderation/reports", Report(ModerationTargetType.Story, story.Id), Json),
            Clone(reporter).PostAsJsonAsync("/api/v1/moderation/reports", Report(ModerationTargetType.Story, story.Id), Json));
        Assert.Equal(1, duplicateAttempts.Count(x => x.StatusCode == HttpStatusCode.Created));
        Assert.Equal(1, duplicateAttempts.Count(x => x.StatusCode == HttpStatusCode.Conflict));

        var hideAttempts = await Task.WhenAll(
            moderator.Client.PostAsJsonAsync("/api/v1/moderation/actions/hide", Action(story.Id), Json),
            secondModerator.Client.PostAsJsonAsync("/api/v1/moderation/actions/hide", Action(story.Id), Json));
        Assert.Equal(1, hideAttempts.Count(x => x.StatusCode == HttpStatusCode.OK));
        Assert.Equal(1, hideAttempts.Count(x => x.StatusCode == HttpStatusCode.Conflict));

        await using var scope = fixture.RequireFactory().Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<NovelVerseDbContext>();
        Assert.Equal(1, await db.ModerationAudits.CountAsync(x =>
            x.TargetId == story.Id && x.Action == ModerationAuditAction.StoryHidden));
        Assert.Equal(ModerationVisibility.Hidden,
            (await db.Stories.AsNoTracking().SingleAsync(x => x.Id == story.Id)).ModerationVisibility);
    }

    [Fact]
    public async Task UserProfileHide_DoesNotSuspendLoginOrHideAuthoredStories_AndCanRestore()
    {
        var creator = await User("profile-creator");
        var moderator = await User("profile-moderator", UserRole.Moderator);
        var (story, _, _) = await PublishedStory(creator.UserId, "Independent Author Story", 1);
        Assert.Equal(HttpStatusCode.OK, (await moderator.Client.PostAsJsonAsync(
            "/api/v1/moderation/actions/hide", Action(creator.UserId, ModerationTargetType.User), Json)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await creator.Client.GetAsync("/api/v1/users/me")).StatusCode);
        Assert.Contains((await Stories()).Items, x => x.Id == story.Id);
        var reporter = await User("profile-reporter");
        Assert.Equal(HttpStatusCode.NotFound, (await reporter.Client.PostAsJsonAsync(
            "/api/v1/moderation/reports", Report(ModerationTargetType.User, creator.UserId), Json)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await moderator.Client.PostAsJsonAsync(
            "/api/v1/moderation/actions/restore", Action(creator.UserId, ModerationTargetType.User), Json)).StatusCode);
    }

    [Fact]
    public async Task OpenApi_DocumentsModerationSecurityEnumsAndProblemResponses()
    {
        using var response = await fixture.RequireFactory().CreateClient().GetAsync("/openapi/v1.json");
        response.EnsureSuccessStatusCode();
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var root = document.RootElement;
        var paths = root.GetProperty("paths");
        foreach (var path in new[]
        {
            "/api/v1/moderation/reports",
            "/api/v1/moderation/reports/{reportId}",
            "/api/v1/moderation/reports/{reportId}/workflow",
            "/api/v1/moderation/actions/hide",
            "/api/v1/moderation/actions/restore"
        })
            Assert.True(paths.TryGetProperty(path, out _), $"Missing OpenAPI path {path}.");
        var submit = paths.GetProperty("/api/v1/moderation/reports").GetProperty("post");
        Assert.True(submit.GetProperty("security").GetArrayLength() > 0);
        foreach (var status in new[] { "201", "400", "401", "404", "409" })
            Assert.True(submit.GetProperty("responses").TryGetProperty(status, out _), $"Missing submit response {status}.");
        var hide = paths.GetProperty("/api/v1/moderation/actions/hide").GetProperty("post");
        foreach (var status in new[] { "200", "400", "401", "403", "404", "409" })
            Assert.True(hide.GetProperty("responses").TryGetProperty(status, out _), $"Missing hide response {status}.");
        var openApi = document.RootElement.GetRawText();
        foreach (var enumValue in new[]
        {
            "STORY", "EPISODE", "USER",
            "SPAM", "COPYRIGHT", "HARASSMENT", "HATE", "SEXUAL_CONTENT", "VIOLENCE",
            "SELF_HARM", "MISINFORMATION", "IMPERSONATION", "PRIVACY", "OTHER",
            "OPEN", "UNDER_REVIEW", "ACTION_TAKEN", "DISMISSED"
        })
            Assert.Contains($"\"{enumValue}\"", openApi, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ForcedTransactionFailure_RollsBackPendingAudit()
    {
        var moderator = await User("rollback-moderator", UserRole.Moderator);
        var operationId = Guid.NewGuid();
        await using var scope = fixture.RequireFactory().Services.CreateAsyncScope();
        var repository = scope.ServiceProvider.GetRequiredService<
            NovelVerse.Application.Features.Moderation.Interfaces.IModerationRepository>();
        await Assert.ThrowsAsync<InvalidOperationException>(() => repository.ExecuteAsync<bool>(_ =>
        {
            repository.Add(new ModerationAudit(Guid.NewGuid(), moderator.UserId,
                ModerationAuditAction.StoryHidden, ModerationTargetType.Story, Guid.NewGuid(), null,
                ModerationReason.Other, null, "Visible", "Hidden", DateTimeOffset.UtcNow, operationId));
            throw new InvalidOperationException("forced rollback");
        }, CancellationToken.None));
        var db = scope.ServiceProvider.GetRequiredService<NovelVerseDbContext>();
        Assert.False(await db.ModerationAudits.AsNoTracking().AnyAsync(x => x.OperationId == operationId));
    }

    private async Task<(HttpClient Client, Guid UserId, string CreatorSlug, string Token)> User(
        string prefix, UserRole role = UserRole.User)
    {
        var subject = $"{prefix}-{Guid.NewGuid():N}";
        var request = new DevelopmentSocialSignInRequest(
            SocialProvider.Google, subject, $"{Guid.NewGuid():N}@moderation.test", prefix);
        await using var scope = fixture.RequireFactory().Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var first = await services.GetRequiredService<IUserService>()
            .DevelopmentSocialSignInAsync(request, CancellationToken.None);
        var db = services.GetRequiredService<NovelVerseDbContext>();
        var documents = await db.LegalDocuments.Where(x => x.IsActive && x.IsRequired).Select(x => x.Id).ToArrayAsync();
        await services.GetRequiredService<ILegalDocumentService>().AcceptAsync(first.User.Id,
            new AcceptLegalDocumentsRequest(documents, AcceptanceSource.Development), CancellationToken.None);
        var slug = $"{prefix}-{first.User.Id:N}";
        await db.UserProfiles.Where(x => x.UserId == first.User.Id)
            .ExecuteUpdateAsync(x => x.SetProperty(p => p.CreatorSlug, slug));
        if (role == UserRole.Moderator)
            await db.Users.Where(x => x.Id == first.User.Id).ExecuteUpdateAsync(x => x.SetProperty(u => u.Role, role));
        db.ChangeTracker.Clear();
        var signed = await services.GetRequiredService<IUserService>()
            .DevelopmentSocialSignInAsync(request, CancellationToken.None);
        var client = fixture.RequireFactory().CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", signed.Tokens.AccessToken);
        return (client, first.User.Id, slug, signed.Tokens.AccessToken);
    }

    private HttpClient Clone((HttpClient Client, Guid UserId, string CreatorSlug, string Token) user)
    {
        var client = fixture.RequireFactory().CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", user.Token);
        return client;
    }

    private async Task<(NovelVerse.Domain.Entities.Story Story,
        NovelVerse.Domain.Entities.Episode Latest,
        NovelVerse.Domain.Entities.Episode First)> PublishedStory(
        Guid creatorId, string title, int episodeCount)
    {
        await using var scope = fixture.RequireFactory().Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<NovelVerseDbContext>();
        var now = DateTimeOffset.UtcNow;
        var story = new NovelVerse.Domain.Entities.Story(Guid.NewGuid(), creatorId, title,
            $"{title.ToLowerInvariant().Replace(' ', '-')}-{Guid.NewGuid():N}", "moderation integration", "th",
            StoryVisibility.Public, ContentRating.General, null, now);
        story.Publish(now.AddMilliseconds(1));
        db.Stories.Add(story);
        NovelVerse.Domain.Entities.Episode? first = null;
        NovelVerse.Domain.Entities.Episode? latest = null;
        for (var index = 1; index <= episodeCount; index++)
        {
            var episode = new NovelVerse.Domain.Entities.Episode(Guid.NewGuid(), story.Id, $"Episode {index}",
                $"episode-{index}-{Guid.NewGuid():N}", index, index, EpisodeVisibility.Public, null, now);
            episode.Publish(now.AddSeconds(index));
            db.Episodes.Add(episode);
            first ??= episode;
            latest = episode;
        }
        await db.SaveChangesAsync();
        return (story, latest!, first!);
    }

    private async Task<NovelVerse.Domain.Entities.Story> DraftStory(Guid creatorId, string title)
    {
        await using var scope = fixture.RequireFactory().Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<NovelVerseDbContext>();
        var story = new NovelVerse.Domain.Entities.Story(Guid.NewGuid(), creatorId, title,
            $"private-{Guid.NewGuid():N}", null, "th", StoryVisibility.Unlisted,
            ContentRating.General, null, DateTimeOffset.UtcNow);
        db.Stories.Add(story);
        await db.SaveChangesAsync();
        return story;
    }

    private static CreateModerationReportRequest Report(ModerationTargetType type, Guid id,
        ModerationReason reason = ModerationReason.Spam, string? comment = null) => new(type, id, reason, comment);
    private static ModerationActionRequest Action(Guid id,
        ModerationTargetType type = ModerationTargetType.Story) =>
        new(type, id, null, ModerationReason.Other, "integration moderation");
    private static async Task<ModerationReportResponse> Submit(
        HttpClient client, CreateModerationReportRequest request)
    {
        using var response = await client.PostAsJsonAsync("/api/v1/moderation/reports", request, Json);
        if (!response.IsSuccessStatusCode)
            throw new HttpRequestException($"{response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<ModerationReportResponse>(Json))!;
    }
    private static async Task<ModerationReportDetailResponse> Workflow(
        HttpClient client, Guid reportId, ModerationReportStatus status, string? note = null)
    {
        using var response = await client.PatchAsJsonAsync($"/api/v1/moderation/reports/{reportId}/workflow",
            new ModerationWorkflowRequest(status, note), Json);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<ModerationReportDetailResponse>(Json))!;
    }
    private async Task<PagedResponse<PublicStoryResponse>> Stories(string query = "") =>
        (await fixture.RequireFactory().CreateClient().GetFromJsonAsync<PagedResponse<PublicStoryResponse>>(
            $"/api/v1/stories?pageSize=100{(query.Length > 0 ? "&" + query : "")}", Json))!;
}
