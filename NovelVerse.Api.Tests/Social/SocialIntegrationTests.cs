using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NovelVerse.Api.Tests.Identity;
using NovelVerse.Application.Features.Identity;
using NovelVerse.Application.Features.Identity.Interfaces;
using NovelVerse.Application.Features.Identity.Requests;
using NovelVerse.Application.Features.Social;
using NovelVerse.Domain.Entities;
using NovelVerse.Domain.Enums;
using NovelVerse.Infrastructure.Persistence;

namespace NovelVerse.Api.Tests.Social;

public sealed class SocialIntegrationTests(PostgreSqlIdentityFixture fixture) : IClassFixture<PostgreSqlIdentityFixture>
{
    [Fact]
    public async Task AnonymousMutationIsUnauthorized()
    {
        var response = await fixture.RequireFactory().CreateClient().PutAsync($"/api/v1/stories/{Guid.NewGuid()}/like", null);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task LikeIsIdempotentAndUnlikeIsIdempotent()
    {
        var (story, owner, profile) = await CreateFixture();
        await using var scope = fixture.RequireFactory().Services.CreateAsyncScope();
        var service = scope.ServiceProvider.GetRequiredService<ISocialEngagementService>();
        var db = scope.ServiceProvider.GetRequiredService<NovelVerseDbContext>();
        var first = await service.LikeAsync(owner.Id, story.Id, default);
        var second = await service.LikeAsync(owner.Id, story.Id, default);
        Assert.True(first.IsActive); Assert.True(second.IsActive);
        Assert.Equal(1, await db.StoryLikes.CountAsync(x => x.UserId == owner.Id && x.StoryId == story.Id));
        Assert.False((await service.UnlikeAsync(owner.Id, story.Id, default)).IsActive);
        Assert.False((await service.UnlikeAsync(owner.Id, story.Id, default)).IsActive);
    }

    [Fact]
    public async Task FollowIsIdempotentAndSelfFollowIsRejected()
    {
        var (_, owner, profile) = await CreateFixture();
        await using var scope = fixture.RequireFactory().Services.CreateAsyncScope();
        var service = scope.ServiceProvider.GetRequiredService<ISocialEngagementService>();
        var db = scope.ServiceProvider.GetRequiredService<NovelVerseDbContext>();
        await Assert.ThrowsAsync<NovelVerse.Application.Common.Exceptions.ValidationException>(() => service.FollowAsync(owner.Id, profile.Id, default));
        var follower = new User(Guid.NewGuid(), DateTimeOffset.UtcNow); follower.Activate(DateTimeOffset.UtcNow); db.Users.Add(follower); await db.SaveChangesAsync();
        Assert.True((await service.FollowAsync(follower.Id, profile.Id, default)).IsActive);
        Assert.True((await service.FollowAsync(follower.Id, profile.Id, default)).IsActive);
        Assert.Equal(1, await db.CreatorFollows.CountAsync(x => x.FollowerUserId == follower.Id && x.CreatorProfileId == profile.Id));
    }

    [Fact]
    public async Task HiddenStoryRejectsLikeWithoutChangingRelationship()
    {
        var (story, owner, _) = await CreateFixture();
        await using var scope = fixture.RequireFactory().Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<NovelVerseDbContext>();
        var service = scope.ServiceProvider.GetRequiredService<ISocialEngagementService>();
        await db.Stories.Where(x => x.Id == story.Id).ExecuteUpdateAsync(x => x.SetProperty(s => s.ModerationVisibility, ModerationVisibility.Hidden));
        await Assert.ThrowsAsync<NovelVerse.Application.Common.Exceptions.NotFoundException>(() => service.LikeAsync(owner.Id, story.Id, default));
        Assert.Equal(0, await db.StoryLikes.CountAsync(x => x.StoryId == story.Id));
    }

    [Fact]
    public async Task ConcurrentLikesAndUnlikesAreIdempotentAndIsolated()
    {
        var (story, owner, _) = await CreateFixture();
        var other = await CreateUser();
        var before = story.UpdatedAt;

        await Concurrent(
            () => Like(owner.Id, story.Id),
            () => Like(owner.Id, story.Id));
        await Concurrent(
            () => Like(other.Id, story.Id),
            () => Like(other.Id, story.Id));
        await using (var scope = fixture.RequireFactory().Services.CreateAsyncScope())
            Assert.Equal(2, await scope.ServiceProvider.GetRequiredService<NovelVerseDbContext>().StoryLikes.CountAsync(x => x.StoryId == story.Id));

        await Concurrent(
            () => Unlike(owner.Id, story.Id),
            () => Unlike(owner.Id, story.Id));
        await using var finalScope = fixture.RequireFactory().Services.CreateAsyncScope();
        var db = finalScope.ServiceProvider.GetRequiredService<NovelVerseDbContext>();
        Assert.Equal(1, await db.StoryLikes.CountAsync(x => x.StoryId == story.Id));
        Assert.Equal(1, await db.StoryLikes.CountAsync(x => x.UserId == other.Id && x.StoryId == story.Id));
        var persistedUpdatedAt = await db.Stories.Where(x => x.Id == story.Id).Select(x => x.UpdatedAt).SingleAsync();
        Assert.InRange((persistedUpdatedAt - before).Duration(), TimeSpan.Zero, TimeSpan.FromMilliseconds(1));
        Assert.Equal(0, await db.ModerationAudits.CountAsync(x => x.TargetId == story.Id));
        Assert.Equal(0, await db.EngagementSessions.CountAsync(x => x.StoryId == story.Id));
        Assert.Equal(0, await db.EngagementActivityFacts.CountAsync());
    }

    [Fact]
    public async Task LikeRacingUnlikeLeavesCountMatchingPersistedTruth()
    {
        var (story, owner, _) = await CreateFixture();
        await Like(owner.Id, story.Id);
        await Concurrent(() => Like(owner.Id, story.Id), () => Unlike(owner.Id, story.Id));
        await using var scope = fixture.RequireFactory().Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<NovelVerseDbContext>();
        var rows = await db.StoryLikes.CountAsync(x => x.UserId == owner.Id && x.StoryId == story.Id);
        Assert.InRange(rows, 0, 1);
        Assert.Equal(rows == 1, await scope.ServiceProvider.GetRequiredService<ISocialEngagementService>().IsLikedAsync(owner.Id, story.Id, default));
    }

    [Fact]
    public async Task ConcurrentFollowsAndUnfollowsAreIdempotentAndIsolated()
    {
        var (_, _, profile) = await CreateFixture();
        var first = await CreateUser();
        var second = await CreateUser();
        await Concurrent(() => Follow(first.Id, profile.Id), () => Follow(first.Id, profile.Id));
        await Concurrent(() => Follow(second.Id, profile.Id), () => Follow(second.Id, profile.Id));
        await using (var scope = fixture.RequireFactory().Services.CreateAsyncScope())
            Assert.Equal(2, await scope.ServiceProvider.GetRequiredService<NovelVerseDbContext>().CreatorFollows.CountAsync(x => x.CreatorProfileId == profile.Id));
        await Concurrent(() => Unfollow(first.Id, profile.Id), () => Unfollow(first.Id, profile.Id));
        await using var finalScope = fixture.RequireFactory().Services.CreateAsyncScope();
        var db = finalScope.ServiceProvider.GetRequiredService<NovelVerseDbContext>();
        Assert.Equal(1, await db.CreatorFollows.CountAsync(x => x.CreatorProfileId == profile.Id));
        Assert.Equal(1, await db.CreatorFollows.CountAsync(x => x.FollowerUserId == second.Id && x.CreatorProfileId == profile.Id));
    }

    [Fact]
    public async Task FollowRacingUnfollowAndConcurrentSelfFollowRemainConsistent()
    {
        var (_, owner, profile) = await CreateFixture();
        var follower = await CreateUser();
        await Follow(follower.Id, profile.Id);
        await Concurrent(() => Follow(follower.Id, profile.Id), () => Unfollow(follower.Id, profile.Id));
        var attempts = await Task.WhenAll(
            Capture(() => Follow(owner.Id, profile.Id)),
            Capture(() => Follow(owner.Id, profile.Id)));
        Assert.All(attempts, exception => Assert.IsType<NovelVerse.Application.Common.Exceptions.ValidationException>(exception));
        await using var scope = fixture.RequireFactory().Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<NovelVerseDbContext>();
        Assert.InRange(await db.CreatorFollows.CountAsync(x => x.FollowerUserId == follower.Id && x.CreatorProfileId == profile.Id), 0, 1);
        Assert.Equal(0, await db.CreatorFollows.CountAsync(x => x.FollowerUserId == owner.Id && x.CreatorProfileId == profile.Id));
    }

    [Fact]
    public async Task PrivacyCleanupRemovesOnlyDeletingUsersRelationshipsAndIsIdempotent()
    {
        var (firstStory, _, firstProfile) = await CreateFixture();
        var (secondStory, _, secondProfile) = await CreateFixture();
        var deletingUser = await CreateUser();
        var preservedUser = await CreateUser();

        await Like(deletingUser.Id, firstStory.Id);
        await Like(deletingUser.Id, secondStory.Id);
        await Follow(deletingUser.Id, firstProfile.Id);
        await Follow(deletingUser.Id, secondProfile.Id);
        await Like(preservedUser.Id, firstStory.Id);
        await Follow(preservedUser.Id, firstProfile.Id);

        await using var scope = fixture.RequireFactory().Services.CreateAsyncScope();
        var privacy = scope.ServiceProvider.GetRequiredService<ISocialPrivacyService>();
        var db = scope.ServiceProvider.GetRequiredService<NovelVerseDbContext>();

        Assert.Equal(
            new SocialPrivacyResult(
                StoryLikes: 2,
                OutgoingFollows: 2,
                NotificationOutboxActorsScrubbed: 2),
            await privacy.UnlinkUserAsync(deletingUser.Id));
        Assert.Equal(
            new SocialPrivacyResult(0, 0, 0),
            await privacy.UnlinkUserAsync(deletingUser.Id));

        Assert.Equal(0, await db.StoryLikes.CountAsync(x => x.UserId == deletingUser.Id));
        Assert.Equal(0, await db.CreatorFollows.CountAsync(x => x.FollowerUserId == deletingUser.Id));
        Assert.Equal(1, await db.StoryLikes.CountAsync(x => x.UserId == preservedUser.Id));
        Assert.Equal(1, await db.CreatorFollows.CountAsync(x => x.FollowerUserId == preservedUser.Id));
        Assert.Equal(1, await db.StoryLikes.CountAsync(x => x.StoryId == firstStory.Id));
        Assert.Equal(1, await db.CreatorFollows.CountAsync(x => x.CreatorProfileId == firstProfile.Id));

        db.Users.Remove(await db.Users.SingleAsync(x => x.Id == deletingUser.Id));
        await db.SaveChangesAsync();
        Assert.False(await db.Users.AnyAsync(x => x.Id == deletingUser.Id));

        var likeForeignKeys = db.Model.FindEntityType(typeof(StoryLike))!.GetForeignKeys();
        var followForeignKeys = db.Model.FindEntityType(typeof(CreatorFollow))!.GetForeignKeys();
        Assert.All(likeForeignKeys, foreignKey => Assert.Equal(DeleteBehavior.Restrict, foreignKey.DeleteBehavior));
        Assert.All(followForeignKeys, foreignKey => Assert.Equal(DeleteBehavior.Restrict, foreignKey.DeleteBehavior));
    }

    [Fact]
    public async Task PrivacyCleanupParticipatesInProfileDeletionTransaction()
    {
        var (_, deletingCreator, deletingProfile) = await CreateFixture();
        var (_, _, preservedProfile) = await CreateFixture();
        var follower = await CreateUser();
        var preservedFollower = await CreateUser();
        await Follow(follower.Id, deletingProfile.Id);
        await Follow(deletingCreator.Id, preservedProfile.Id);
        await Follow(preservedFollower.Id, preservedProfile.Id);

        await using var scope = fixture.RequireFactory().Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<NovelVerseDbContext>();
        await using var transaction = await db.Database.BeginTransactionAsync();
        var result = await scope.ServiceProvider
            .GetRequiredService<ISocialPrivacyService>()
            .UnlinkUserAsync(deletingCreator.Id);
        db.UserProfiles.Remove(await db.UserProfiles.SingleAsync(x => x.Id == deletingProfile.Id));
        await db.SaveChangesAsync();
        await transaction.CommitAsync();

        Assert.Equal(new SocialPrivacyResult(
            OutgoingFollows: 1,
            IncomingFollows: 1,
            NotificationOutboxDeleted: 1,
            NotificationOutboxActorsScrubbed: 1), result);
        Assert.False(await db.UserProfiles.AnyAsync(x => x.Id == deletingProfile.Id));
        Assert.Equal(0, await db.CreatorFollows.CountAsync(x =>
            x.CreatorProfileId == deletingProfile.Id ||
            x.FollowerUserId == deletingCreator.Id));
        Assert.Equal(1, await db.CreatorFollows.CountAsync(x =>
            x.CreatorProfileId == preservedProfile.Id &&
            x.FollowerUserId == preservedFollower.Id));
    }

    [Fact]
    public async Task AuthoritativeAccountDeletionBoundaryPreventsRacingLikeAndFollowRecreation()
    {
        var (story, _, profile) = await CreateFixture();
        var actor = await AuthenticatedClient();
        await Like(actor.UserId, story.Id);
        await Follow(actor.UserId, profile.Id);

        await using var deletionScope = fixture.RequireFactory().Services.CreateAsyncScope();
        var deletionDb = deletionScope.ServiceProvider.GetRequiredService<NovelVerseDbContext>();
        await using var transaction = await deletionDb.Database.BeginTransactionAsync();
        Assert.Equal(
            new SocialPrivacyResult(
                StoryLikes: 1,
                OutgoingFollows: 1,
                NotificationOutboxActorsScrubbed: 1),
            await deletionScope.ServiceProvider
                .GetRequiredService<ISocialPrivacyService>()
                .UnlinkUserAsync(actor.UserId));
        Assert.Equal(1, await deletionDb.Users
            .Where(x => x.Id == actor.UserId)
            .ExecuteDeleteAsync());

        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        async Task<HttpStatusCode> MutateAfterBoundary(HttpMethod method, string path)
        {
            started.TrySetResult();
            return (await actor.Client.SendAsync(new HttpRequestMessage(method, path))).StatusCode;
        }
        var like = MutateAfterBoundary(HttpMethod.Put, $"/api/v1/stories/{story.Id}/like");
        var follow = MutateAfterBoundary(HttpMethod.Put, $"/api/v1/creators/{profile.Id}/follow");
        await started.Task;
        await transaction.CommitAsync();

        Assert.All(await Task.WhenAll(like, follow), status => Assert.Equal(HttpStatusCode.Unauthorized, status));
        await using var verificationScope = fixture.RequireFactory().Services.CreateAsyncScope();
        var verificationDb = verificationScope.ServiceProvider.GetRequiredService<NovelVerseDbContext>();
        Assert.Equal(0, await verificationDb.StoryLikes.CountAsync(x => x.UserId == actor.UserId));
        Assert.Equal(0, await verificationDb.CreatorFollows.CountAsync(x => x.FollowerUserId == actor.UserId));
    }

    [Fact]
    public async Task SocialStateReadsDoNotConsumeMutationQuota()
    {
        var (story, _, profile) = await CreateFixture();
        var first = await AuthenticatedClient();
        for (var index = 0; index < 40; index++)
            Assert.Equal(HttpStatusCode.OK, (await first.Client.GetAsync($"/api/v1/social/stories/{story.Id}/like-state")).StatusCode);
        for (var index = 0; index < 20; index++)
            Assert.Equal(HttpStatusCode.OK, (await first.Client.PutAsync($"/api/v1/stories/{story.Id}/like", null)).StatusCode);
        var rejected = await first.Client.PutAsync($"/api/v1/stories/{story.Id}/like", null);
        Assert.Equal(HttpStatusCode.TooManyRequests, rejected.StatusCode);
        Assert.Equal("application/problem+json", rejected.Content.Headers.ContentType?.MediaType);
        using var problem = JsonDocument.Parse(await rejected.Content.ReadAsStringAsync());
        Assert.Equal(429, problem.RootElement.GetProperty("status").GetInt32());
        Assert.Equal(HttpStatusCode.OK, (await first.Client.GetAsync($"/api/v1/social/stories/{story.Id}/like-state")).StatusCode);

        var second = await AuthenticatedClient();
        Assert.Equal(HttpStatusCode.OK, (await second.Client.PutAsync($"/api/v1/stories/{story.Id}/like", null)).StatusCode);
        await using var scope = fixture.RequireFactory().Services.CreateAsyncScope();
        Assert.Equal(2, await scope.ServiceProvider.GetRequiredService<NovelVerseDbContext>().StoryLikes.CountAsync(x => x.StoryId == story.Id));
        Assert.Equal(HttpStatusCode.OK, (await fixture.RequireFactory().CreateClient().GetAsync($"/api/v1/stories/{profile.CreatorSlug}/{story.Slug}")).StatusCode);
    }

    [Fact]
    public async Task SocialMutationRateLimitRejectsFollowBurstWithoutChangingTruth()
    {
        var (_, _, profile) = await CreateFixture();
        var actor = await AuthenticatedClient();
        for (var index = 0; index < 20; index++)
            Assert.Equal(HttpStatusCode.OK, (await actor.Client.PutAsync($"/api/v1/creators/{profile.Id}/follow", null)).StatusCode);
        var rejected = await actor.Client.DeleteAsync($"/api/v1/creators/{profile.Id}/follow");
        Assert.Equal(HttpStatusCode.TooManyRequests, rejected.StatusCode);
        Assert.Equal("application/problem+json", rejected.Content.Headers.ContentType?.MediaType);
        await using var scope = fixture.RequireFactory().Services.CreateAsyncScope();
        Assert.Equal(1, await scope.ServiceProvider.GetRequiredService<NovelVerseDbContext>().CreatorFollows.CountAsync(x => x.FollowerUserId == actor.UserId && x.CreatorProfileId == profile.Id));
    }

    [Fact]
    public async Task RuntimeOpenApiDocumentsSocialMutationsSecurityAndProblemResponsesOnly()
    {
        using var document = JsonDocument.Parse(await fixture.RequireFactory().CreateClient().GetStringAsync("/openapi/v1.json"));
        var paths = document.RootElement.GetProperty("paths");
        foreach (var (path, method, problemStatuses) in new[]
        {
            ("/api/v1/stories/{storyId}/like", "put", new[] { "401", "404", "429" }),
            ("/api/v1/stories/{storyId}/like", "delete", new[] { "401", "429" }),
            ("/api/v1/creators/{creatorProfileId}/follow", "put", new[] { "400", "401", "404", "429" }),
            ("/api/v1/creators/{creatorProfileId}/follow", "delete", new[] { "401", "429" }),
            ("/api/v1/creators/by-slug/{slug}/follow", "put", new[] { "400", "401", "404", "429" }),
            ("/api/v1/creators/by-slug/{slug}/follow", "delete", new[] { "401", "429" })
        })
        {
            var operation = paths.GetProperty(path).GetProperty(method);
            Assert.True(operation.TryGetProperty("security", out var security) && security.GetArrayLength() > 0);
            Assert.False(operation.TryGetProperty("requestBody", out _));
            var responses = operation.GetProperty("responses");
            AssertResponseMediaType(responses.GetProperty("200"), "application/json");
            foreach (var status in problemStatuses)
                AssertResponseMediaType(responses.GetProperty(status), "application/problem+json");
            Assert.False(responses.TryGetProperty("409", out _));
            if (method == "delete")
            {
                Assert.False(responses.TryGetProperty("400", out _));
                Assert.False(responses.TryGetProperty("404", out _));
            }
        }
        Assert.True(paths.TryGetProperty("/api/v1/social/stories/{storyId}/like-state", out _));
        Assert.True(paths.TryGetProperty("/api/v1/social/creators/by-slug/{slug}/follow-state", out _));
        var socialSchema = document.RootElement.GetProperty("components").GetProperty("schemas").GetProperty("SocialStateResponse");
        Assert.True(socialSchema.GetProperty("properties").TryGetProperty("isActive", out _));
        Assert.False(socialSchema.GetProperty("properties").TryGetProperty("userId", out _));
        Assert.DoesNotContain(paths.EnumerateObject(), path =>
            path.Name.Contains("popular", StringComparison.OrdinalIgnoreCase) ||
            path.Name.Contains("trending", StringComparison.OrdinalIgnoreCase) ||
            path.Name.Contains("recommendation", StringComparison.OrdinalIgnoreCase) ||
            path.Name.Contains("social-feed", StringComparison.OrdinalIgnoreCase));
    }

    private static void AssertResponseMediaType(JsonElement response, string expected)
    {
        var mediaTypes = response.GetProperty("content").EnumerateObject().Select(x => x.Name).ToArray();
        Assert.Equal([expected], mediaTypes);
    }

    private async Task Like(Guid userId, Guid storyId) { await using var scope = fixture.RequireFactory().Services.CreateAsyncScope(); await scope.ServiceProvider.GetRequiredService<ISocialEngagementService>().LikeAsync(userId, storyId, default); }
    private async Task Unlike(Guid userId, Guid storyId) { await using var scope = fixture.RequireFactory().Services.CreateAsyncScope(); await scope.ServiceProvider.GetRequiredService<ISocialEngagementService>().UnlikeAsync(userId, storyId, default); }
    private async Task Follow(Guid userId, Guid profileId) { await using var scope = fixture.RequireFactory().Services.CreateAsyncScope(); await scope.ServiceProvider.GetRequiredService<ISocialEngagementService>().FollowAsync(userId, profileId, default); }
    private async Task Unfollow(Guid userId, Guid profileId) { await using var scope = fixture.RequireFactory().Services.CreateAsyncScope(); await scope.ServiceProvider.GetRequiredService<ISocialEngagementService>().UnfollowAsync(userId, profileId, default); }
    private static async Task<Exception?> Capture(Func<Task> action) { try { await action(); return null; } catch (Exception exception) { return exception; } }
    private static async Task Concurrent(Func<Task> first, Func<Task> second)
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        async Task Run(Func<Task> action) { await gate.Task; await action(); }
        var tasks = new[] { Run(first), Run(second) }; gate.SetResult(); await Task.WhenAll(tasks);
    }
    private async Task<User> CreateUser()
    {
        await using var scope = fixture.RequireFactory().Services.CreateAsyncScope();
        var user = new User(Guid.NewGuid(), DateTimeOffset.UtcNow); user.Activate(DateTimeOffset.UtcNow);
        var db = scope.ServiceProvider.GetRequiredService<NovelVerseDbContext>(); db.Users.Add(user); await db.SaveChangesAsync(); return user;
    }
    private async Task<(HttpClient Client, Guid UserId)> AuthenticatedClient()
    {
        await using var scope = fixture.RequireFactory().Services.CreateAsyncScope();
        var signIn = await scope.ServiceProvider.GetRequiredService<IUserService>().DevelopmentSocialSignInAsync(
            new DevelopmentSocialSignInRequest(SocialProvider.Google, Guid.NewGuid().ToString(), $"{Guid.NewGuid():N}@test.local", "Social Actor"), default);
        var client = fixture.RequireFactory().CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", signIn.Tokens.AccessToken);
        return (client, signIn.User.Id);
    }

    private async Task<(NovelVerse.Domain.Entities.Story Story, User Owner, UserProfile Profile)> CreateFixture()
    {
        await using var scope = fixture.RequireFactory().Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<NovelVerseDbContext>(); var now = DateTimeOffset.UtcNow;
        var owner = new User(Guid.NewGuid(), now); owner.Activate(now); db.Users.Add(owner);
        var profile = new UserProfile(Guid.NewGuid(), owner.Id, "Social Creator", now); profile.UpdateCreatorProfile("Social Creator", $"social-{Guid.NewGuid():N}", now); db.UserProfiles.Add(profile);
        var story = new NovelVerse.Domain.Entities.Story(Guid.NewGuid(), owner.Id, "Social Story", $"social-{Guid.NewGuid():N}", "test", "th", StoryVisibility.Public, ContentRating.General, null, now); story.Publish(now); db.Stories.Add(story);
        var episode = new NovelVerse.Domain.Entities.Episode(Guid.NewGuid(), story.Id, "Episode", $"episode-{Guid.NewGuid():N}", 1, 1, EpisodeVisibility.Public, null, now); episode.Publish(now); db.Episodes.Add(episode);
        db.EpisodeContentBlocks.Add(new EpisodeContentBlock(Guid.NewGuid(), episode.Id, EpisodeContentBlockType.Text, 1, "content", null, now)); await db.SaveChangesAsync(); return (story, owner, profile);
    }
}
