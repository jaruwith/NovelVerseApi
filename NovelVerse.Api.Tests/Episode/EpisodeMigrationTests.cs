using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using NovelVerse.Infrastructure.Persistence;
using Testcontainers.PostgreSql;

namespace NovelVerse.Api.Tests.Episode;

public sealed class EpisodeMigrationTests
{
    [Fact]
    public async Task ExistingStoryUpgradesWithSafeTypeAndReadingModeDefaults()
    {
        await using var container = new PostgreSqlBuilder("postgres:16-alpine")
            .WithDatabase("episode_migration").WithUsername("novelverse")
            .WithPassword("novelverse_tests").Build();
        await container.StartAsync();
        var options = new DbContextOptionsBuilder<NovelVerseDbContext>()
            .UseNpgsql(container.GetConnectionString()).Options;
        await using var db = new NovelVerseDbContext(options);
        var migrator = db.Database.GetService<IMigrator>();
        await migrator.MigrateAsync("20260720175134_StoryModule");
        var userId = Guid.NewGuid();
        var storyId = Guid.NewGuid();
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"""INSERT INTO users (id,status,created_at,updated_at) VALUES ({userId},'Active',now(),now())""");
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"""INSERT INTO stories (id,creator_user_id,title,slug,language_code,status,visibility,content_rating,created_at,updated_at) VALUES ({storyId},{userId},'Existing','existing','th','Draft','Public','General',now(),now())""");
        await db.Database.MigrateAsync();
        db.ChangeTracker.Clear();
        var story = await db.Stories.SingleAsync(x => x.Id == storyId);
        Assert.Equal(Domain.Enums.StoryType.Novel, story.StoryType);
        Assert.Equal(Domain.Enums.ReadingMode.Vertical, story.ReadingMode);
    }
}
