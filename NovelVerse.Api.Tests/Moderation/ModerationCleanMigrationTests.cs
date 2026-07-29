using System.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NovelVerse.Api.Tests.Identity;
using NovelVerse.Application.Features.Moderation.Interfaces;
using NovelVerse.Application.Features.Moderation.Requests;
using NovelVerse.Domain.Entities;
using NovelVerse.Domain.Enums;
using NovelVerse.Infrastructure.Persistence;

namespace NovelVerse.Api.Tests.Moderation;

public sealed class ModerationCleanMigrationTests(PostgreSqlIdentityFixture fixture)
    : IClassFixture<PostgreSqlIdentityFixture>
{
    [Fact]
    public async Task CleanDatabase_HasModerationSchemaConstraintsIndexesAndSupportsTransactionalSmoke()
    {
        await using var scope = fixture.RequireFactory().Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<NovelVerseDbContext>();
        var connection = db.Database.GetDbConnection();
        if (connection.State != ConnectionState.Open) await connection.OpenAsync();

        Assert.Equal(2, await Scalar("""
            SELECT count(*) FROM information_schema.tables
            WHERE table_schema = 'public' AND table_name IN ('moderation_reports','moderation_audits')
            """));
        Assert.True(await Scalar("""
            SELECT count(*) FROM information_schema.columns
            WHERE table_schema = 'public' AND column_name IN
            ('moderation_visibility','moderation_version','moderated_by_user_id')
            AND table_name IN ('stories','episodes','user_profiles')
            """) >= 9);
        Assert.True(await Scalar("""
            SELECT count(*) FROM pg_indexes
            WHERE schemaname = 'public' AND
            (tablename = 'moderation_reports' OR tablename = 'moderation_audits')
            """) >= 8);
        Assert.Equal(1, await Scalar("""
            SELECT count(*) FROM pg_indexes
            WHERE schemaname = 'public' AND tablename = 'moderation_reports'
            AND indexdef ILIKE '%UNIQUE%' AND indexdef ILIKE '%WHERE%'
            AND indexdef ILIKE '%Open%' AND indexdef ILIKE '%UnderReview%'
            """));
        Assert.True(await Scalar("""
            SELECT count(*) FROM information_schema.table_constraints
            WHERE table_schema = 'public' AND constraint_type = 'FOREIGN KEY'
            AND table_name IN ('moderation_reports','moderation_audits')
            """) >= 4);

        var now = DateTimeOffset.UtcNow;
        var reporter = new User(Guid.NewGuid(), now);
        var moderator = new User(Guid.NewGuid(), now);
        reporter.Activate(now); moderator.Activate(now); moderator.SetRole(UserRole.Moderator, now);
        var creator = new User(Guid.NewGuid(), now); creator.Activate(now);
        db.Users.AddRange(reporter, moderator, creator);
        db.UserProfiles.AddRange(
            new UserProfile(Guid.NewGuid(), reporter.Id, "Reporter", now),
            new UserProfile(Guid.NewGuid(), moderator.Id, "Moderator", now),
            Profile(creator.Id, now));
        var story = new NovelVerse.Domain.Entities.Story(Guid.NewGuid(), creator.Id, "Clean Migration Story",
            $"clean-migration-{Guid.NewGuid():N}", "migration smoke", "th", StoryVisibility.Public,
            ContentRating.General, null, now);
        story.Publish(now);
        var episode = new NovelVerse.Domain.Entities.Episode(Guid.NewGuid(), story.Id, "Episode",
            $"episode-{Guid.NewGuid():N}", 1, 1, EpisodeVisibility.Public, null, now);
        episode.Publish(now);
        db.Stories.Add(story); db.Episodes.Add(episode);
        await db.SaveChangesAsync();

        var report = await scope.ServiceProvider.GetRequiredService<IModerationReportService>().SubmitAsync(
            reporter.Id, new CreateModerationReportRequest(
                ModerationTargetType.Story, story.Id, ModerationReason.Spam, "clean migration smoke"),
            CancellationToken.None);
        await scope.ServiceProvider.GetRequiredService<IModerationActionService>().HideAsync(
            moderator.Id, new ModerationActionRequest(ModerationTargetType.Story, story.Id,
                report.Id, ModerationReason.Spam, "verified"), CancellationToken.None);

        db.ChangeTracker.Clear();
        Assert.Equal(ModerationVisibility.Hidden,
            (await db.Stories.AsNoTracking().SingleAsync(x => x.Id == story.Id)).ModerationVisibility);
        Assert.Equal(ModerationReportStatus.ActionTaken,
            (await db.ModerationReports.AsNoTracking().SingleAsync(x => x.Id == report.Id)).Status);
        Assert.Equal(2, await db.ModerationAudits.CountAsync(x => x.ReportId == report.Id));

        async Task<long> Scalar(string sql)
        {
            await using var command = connection.CreateCommand();
            command.CommandText = sql;
            return Convert.ToInt64(await command.ExecuteScalarAsync());
        }
    }

    private static UserProfile Profile(Guid userId, DateTimeOffset now)
    {
        var profile = new UserProfile(Guid.NewGuid(), userId, "Clean Creator", now);
        profile.UpdateCreatorProfile("Clean Creator", $"clean-creator-{userId:N}", now);
        return profile;
    }
}
