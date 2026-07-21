using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NovelVerse.Application.Features.Identity.Interfaces;
using NovelVerse.Application.Features.Identity.Requests;
using NovelVerse.Application.Features.Identity.Responses;
using NovelVerse.Domain.Entities;
using NovelVerse.Domain.Enums;
using NovelVerse.Infrastructure.Persistence;

namespace NovelVerse.Api.Tests.Identity;

public sealed class UserProfileCompletionTests(PostgreSqlIdentityFixture fixture)
    : IClassFixture<PostgreSqlIdentityFixture>
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseUpper) }
    };

    [Fact]
    public async Task ProfileUpdateRequiresAuthentication()
    {
        var client = fixture.RequireFactory().CreateClient();

        var response = await client.PutAsJsonAsync(
            "/api/v1/users/me/profile",
            new UpdateUserProfileRequest("Creator", "creator-slug"));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task ProfileUpdateRequiresActiveUser()
    {
        var (client, _) = await SignIn();

        var response = await client.PutAsJsonAsync(
            "/api/v1/users/me/profile",
            new UpdateUserProfileRequest("Creator", "creator-slug"));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Theory]
    [InlineData("", "valid-slug")]
    [InlineData("Creator", "")]
    [InlineData("Creator", "Uppercase")]
    [InlineData("Creator", "not--kebab")]
    [InlineData("Creator", "spaces are invalid")]
    public async Task ProfileUpdateValidatesRequiredNamesAndKebabCase(
        string displayName,
        string creatorSlug)
    {
        var (client, userId) = await SignIn();
        await Activate(userId);

        var response = await client.PutAsJsonAsync(
            "/api/v1/users/me/profile",
            new UpdateUserProfileRequest(displayName, creatorSlug));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task ActiveUserCanCompleteAndUpdateProfile()
    {
        var (client, userId) = await SignIn();
        await Activate(userId);

        var completed = await PutProfile(client, "First Name", "first-creator");
        var updated = await PutProfile(client, "Updated Name", "updated-creator");

        Assert.Equal("First Name", completed.DisplayName);
        Assert.Equal("first-creator", completed.CreatorSlug);
        Assert.Equal("Updated Name", updated.DisplayName);
        Assert.Equal("updated-creator", updated.CreatorSlug);
    }

    [Fact]
    public async Task CreatorSlugMustBeGloballyUnique()
    {
        var (firstClient, firstUserId) = await SignIn();
        var (secondClient, secondUserId) = await SignIn();
        await Activate(firstUserId);
        await Activate(secondUserId);
        await PutProfile(firstClient, "First", "globally-unique");

        var response = await secondClient.PutAsJsonAsync(
            "/api/v1/users/me/profile",
            new UpdateUserProfileRequest("Second", "globally-unique"));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task PublishedStoryLocksCreatorSlugButNotDisplayName()
    {
        var (client, userId) = await SignIn();
        await Activate(userId);
        await PutProfile(client, "Original", "locked-creator");
        await AddPublishedStory(userId);

        var slugChange = await client.PutAsJsonAsync(
            "/api/v1/users/me/profile",
            new UpdateUserProfileRequest("Changed", "different-creator"));
        var displayNameChange = await PutProfile(client, "Changed", "locked-creator");

        Assert.Equal(HttpStatusCode.Conflict, slugChange.StatusCode);
        Assert.Equal("Changed", displayNameChange.DisplayName);
        Assert.Equal("locked-creator", displayNameChange.CreatorSlug);
    }

    private async Task<(HttpClient Client, Guid UserId)> SignIn()
    {
        await using var scope = fixture.RequireFactory().Services.CreateAsyncScope();
        var result = await scope.ServiceProvider.GetRequiredService<IUserService>()
            .DevelopmentSocialSignInAsync(
                new DevelopmentSocialSignInRequest(
                    SocialProvider.Google,
                    Guid.NewGuid().ToString(),
                    $"{Guid.NewGuid()}@profile.test",
                    "Test User"),
                CancellationToken.None);
        var client = fixture.RequireFactory().CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", result.Tokens.AccessToken);
        return (client, result.User.Id);
    }

    private async Task Activate(Guid userId)
    {
        await using var scope = fixture.RequireFactory().Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<NovelVerseDbContext>();
        var requiredDocumentIds = await db.LegalDocuments
            .Where(document => document.IsActive && document.IsRequired)
            .Select(document => document.Id)
            .ToArrayAsync();
        await scope.ServiceProvider.GetRequiredService<ILegalDocumentService>().AcceptAsync(
            userId,
            new AcceptLegalDocumentsRequest(requiredDocumentIds, AcceptanceSource.Development),
            CancellationToken.None);
    }

    private async Task AddPublishedStory(Guid userId)
    {
        await using var scope = fixture.RequireFactory().Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<NovelVerseDbContext>();
        var now = DateTimeOffset.UtcNow;
        var story = new NovelVerse.Domain.Entities.Story(
            Guid.NewGuid(), userId, "Published", $"published-{Guid.NewGuid():N}", "Ready", "th",
            StoryVisibility.Public, ContentRating.General, null, now);
        story.Publish(now);
        db.Stories.Add(story);
        await db.SaveChangesAsync();
    }

    private static async Task<CurrentUserResponse> PutProfile(
        HttpClient client,
        string displayName,
        string creatorSlug)
    {
        var response = await client.PutAsJsonAsync(
            "/api/v1/users/me/profile",
            new UpdateUserProfileRequest(displayName, creatorSlug));
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<CurrentUserResponse>(Json))!;
    }
}
