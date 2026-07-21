using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NovelVerse.Api.Tests.Identity;
using NovelVerse.Application.Common.Pagination;
using NovelVerse.Application.Features.Identity.Requests;
using NovelVerse.Application.Features.Identity.Responses;
using NovelVerse.Application.Features.Story.Requests;
using NovelVerse.Application.Features.Story.Responses;
using NovelVerse.Application.Features.Story.Services;
using NovelVerse.Domain.Enums;
using NovelVerse.Infrastructure.Persistence;

namespace NovelVerse.Api.Tests.Story;

public sealed class Sprint02ApiSmokeTests(PostgreSqlIdentityFixture fixture)
    : IClassFixture<PostgreSqlIdentityFixture>
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseUpper) }
    };

    [Fact]
    public async Task CompleteSprint02WorkflowRunsThroughRealHttpAndPostgreSql()
    {
        var ownerSignIn = await DevelopmentSignIn("owner");
        Assert.Equal(UserStatus.PendingLegalAcceptance, ownerSignIn.User.Status);
        var owner = AuthorizedClient(ownerSignIn.Tokens.AccessToken);

        var documents = await owner.GetFromJsonAsync<LegalDocumentResponse[]>(
            "/api/v1/legal-documents/current", Json);
        var requiredDocuments = documents!.Where(document => document.IsRequired).ToArray();
        Assert.Contains(requiredDocuments, document =>
            document.DocumentType == LegalDocumentType.TermsOfService);
        Assert.Contains(requiredDocuments, document =>
            document.DocumentType == LegalDocumentType.PrivacyNotice);

        var acceptanceResponse = await owner.PostAsJsonAsync(
            "/api/v1/legal-acceptances",
            new AcceptLegalDocumentsRequest(
                requiredDocuments.Select(document => document.Id).ToArray(),
                AcceptanceSource.Development),
            Json);
        acceptanceResponse.EnsureSuccessStatusCode();
        var acceptance = await acceptanceResponse.Content
            .ReadFromJsonAsync<LegalAcceptanceResponse>(Json);
        Assert.Equal(UserStatus.Active, acceptance!.Status);

        var activeUser = await owner.GetFromJsonAsync<CurrentUserResponse>(
            "/api/v1/users/me", Json);
        Assert.Equal(UserStatus.Active, activeUser!.Status);
        Assert.NotNull(activeUser.ActivatedAt);

        var creatorSlug = $"sprint-two-{ownerSignIn.User.Id:N}";
        var profile = await PutProfile(owner, "Sprint Two Creator", creatorSlug);
        Assert.Equal("Sprint Two Creator", profile.DisplayName);
        Assert.Equal(creatorSlug, profile.CreatorSlug);

        var otherSignIn = await DevelopmentSignIn("other");
        var other = AuthorizedClient(otherSignIn.Tokens.AccessToken);
        await Activate(other, otherSignIn.User.Id);
        var duplicateSlug = await other.PutAsJsonAsync(
            "/api/v1/users/me/profile",
            new UpdateUserProfileRequest("Other Creator", creatorSlug),
            Json);
        Assert.Equal(HttpStatusCode.Conflict, duplicateSlug.StatusCode);

        const string thaiTitle =
            "\u0E19\u0E34\u0E22\u0E32\u0E22\u0E23\u0E31\u0E01 \u0E17\u0E14\u0E2A\u0E2D\u0E1A";
        const string expectedThaiSlug =
            "\u0E19\u0E34\u0E22\u0E32\u0E22\u0E23\u0E31\u0E01-\u0E17\u0E14\u0E2A\u0E2D\u0E1A";
        const string thaiSynopsis =
            "\u0E1E\u0E23\u0E49\u0E2D\u0E21\u0E40\u0E1C\u0E22\u0E41\u0E1E\u0E23\u0E48";
        const string fantasyTag = "\u0E41\u0E1F\u0E19\u0E15\u0E32\u0E0B\u0E35";
        const string testTag = "\u0E17\u0E14\u0E2A\u0E2D\u0E1A";
        var draft = await CreateStory(owner, new CreateStoryRequest(
            thaiTitle,
            Visibility: StoryVisibility.Unlisted));
        Assert.Equal(UserStatus.Active, profile.Status);
        Assert.Equal(StoryStatus.Draft, draft.Status);
        Assert.Equal(expectedThaiSlug, draft.Slug);
        Assert.True(SlugGenerator.IsValid(draft.Slug));
        Assert.Empty(draft.Categories);
        Assert.Empty(draft.Tags);

        var invalidPublish = await owner.PostAsync(
            $"/api/v1/creator/stories/{draft.Id}/publish", null);
        Assert.Equal(HttpStatusCode.BadRequest, invalidPublish.StatusCode);

        var categoryId = await ActiveCategoryId();
        var validDraft = await UpdateStory(owner, draft.Id, new UpdateStoryRequest(
            draft.Title,
            draft.Slug,
            thaiSynopsis,
            draft.LanguageCode,
            StoryVisibility.Unlisted,
            draft.ContentRating,
            draft.CoverMediaAssetId,
            [categoryId],
            [fantasyTag, testTag]));
        Assert.Single(validDraft.Categories);
        Assert.Equal(2, validDraft.Tags.Count);
        Assert.Equal(2, validDraft.Tags.Select(tag => tag.Id).Distinct().Count());
        await AssertJoinCounts(draft.Id, 1, 2);

        var published = await Transition(owner, draft.Id, "publish");
        Assert.Equal(StoryStatus.Published, published.Status);
        Assert.NotNull(published.PublishedAt);

        var publicList = await fixture.RequireFactory().CreateClient()
            .GetFromJsonAsync<PagedResponse<PublicStoryResponse>>("/api/v1/stories", Json);
        Assert.DoesNotContain(publicList!.Items, story => story.Id == draft.Id);

        var directUrl = $"/api/v1/stories/{creatorSlug}/{draft.Slug}";
        var publicDetail = await fixture.RequireFactory().CreateClient()
            .GetFromJsonAsync<PublicStoryResponse>(directUrl, Json);
        Assert.Equal(draft.Id, publicDetail!.Id);
        Assert.Single(publicDetail.Categories);
        Assert.Equal(2, publicDetail.Tags.Count);

        var publishedSlugChange = await owner.PutAsJsonAsync(
            $"/api/v1/creator/stories/{draft.Id}",
            new UpdateStoryRequest(
                draft.Title,
                "changed-after-publish",
                validDraft.Synopsis,
                draft.LanguageCode,
                StoryVisibility.Unlisted,
                draft.ContentRating,
                draft.CoverMediaAssetId,
                [categoryId],
                [fantasyTag, testTag]),
            Json);
        Assert.Equal(HttpStatusCode.Conflict, publishedSlugChange.StatusCode);

        var archived = await Transition(owner, draft.Id, "archive");
        Assert.Equal(StoryStatus.Archived, archived.Status);
        Assert.NotNull(archived.ArchivedAt);
        Assert.Equal(HttpStatusCode.NotFound,
            (await fixture.RequireFactory().CreateClient().GetAsync(directUrl)).StatusCode);

        var restored = await Transition(owner, draft.Id, "restore");
        Assert.Equal(StoryStatus.Draft, restored.Status);
        Assert.Null(restored.ArchivedAt);
        Assert.Null(restored.PublishedAt);
        Assert.Equal(HttpStatusCode.NotFound,
            (await fixture.RequireFactory().CreateClient().GetAsync(directUrl)).StatusCode);

        Assert.Equal(HttpStatusCode.NotFound,
            (await other.GetAsync($"/api/v1/creator/stories/{draft.Id}")).StatusCode);
        var otherUpdate = await other.PutAsJsonAsync(
            $"/api/v1/creator/stories/{draft.Id}",
            new UpdateStoryRequest(
                "Unauthorized change",
                draft.Slug,
                validDraft.Synopsis,
                draft.LanguageCode,
                StoryVisibility.Unlisted,
                draft.ContentRating,
                draft.CoverMediaAssetId,
                [categoryId],
                [fantasyTag, testTag]),
            Json);
        Assert.Equal(HttpStatusCode.NotFound, otherUpdate.StatusCode);

        var delete = await owner.DeleteAsync($"/api/v1/creator/stories/{draft.Id}");
        Assert.Equal(HttpStatusCode.NoContent, delete.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await owner.GetAsync($"/api/v1/creator/stories/{draft.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await fixture.RequireFactory().CreateClient().GetAsync(directUrl)).StatusCode);
        var creatorList = await owner.GetFromJsonAsync<PagedResponse<StorySummaryResponse>>(
            "/api/v1/creator/stories", Json);
        Assert.DoesNotContain(creatorList!.Items, story => story.Id == draft.Id);

        await VerifyRefreshRotationAndLogout(ownerSignIn.Tokens.RefreshToken);
        await VerifyOpenApiAndScalarMetadata();
    }

    private async Task<DevelopmentSignInResponse> DevelopmentSignIn(string role)
    {
        var client = fixture.RequireFactory().CreateClient();
        var response = await client.PostAsJsonAsync(
            "/api/v1/dev/auth/social-sign-in",
            new DevelopmentSocialSignInRequest(
                SocialProvider.Google,
                $"sprint-2-{role}-{Guid.NewGuid()}",
                $"sprint-2-{role}-{Guid.NewGuid()}@smoke.test",
                $"Sprint 2 {role}"),
            Json);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<DevelopmentSignInResponse>(Json))!;
    }

    private async Task Activate(HttpClient client, Guid userId)
    {
        var documents = await client.GetFromJsonAsync<LegalDocumentResponse[]>(
            "/api/v1/legal-documents/current", Json);
        var response = await client.PostAsJsonAsync(
            "/api/v1/legal-acceptances",
            new AcceptLegalDocumentsRequest(
                documents!.Where(document => document.IsRequired)
                    .Select(document => document.Id)
                    .ToArray(),
                AcceptanceSource.Development),
            Json);
        response.EnsureSuccessStatusCode();
        var result = await response.Content.ReadFromJsonAsync<LegalAcceptanceResponse>(Json);
        Assert.Equal(userId, result!.UserId);
        Assert.Equal(UserStatus.Active, result.Status);
    }

    private HttpClient AuthorizedClient(string accessToken)
    {
        var client = fixture.RequireFactory().CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", accessToken);
        return client;
    }

    private static async Task<CurrentUserResponse> PutProfile(
        HttpClient client,
        string displayName,
        string creatorSlug)
    {
        var response = await client.PutAsJsonAsync(
            "/api/v1/users/me/profile",
            new UpdateUserProfileRequest(displayName, creatorSlug),
            Json);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<CurrentUserResponse>(Json))!;
    }

    private async Task<Guid> ActiveCategoryId()
    {
        await using var scope = fixture.RequireFactory().Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<NovelVerseDbContext>()
            .Categories.Where(category => category.IsActive)
            .Select(category => category.Id)
            .FirstAsync();
    }

    private async Task AssertJoinCounts(Guid storyId, int categories, int tags)
    {
        await using var scope = fixture.RequireFactory().Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<NovelVerseDbContext>();
        Assert.Equal(categories,
            await db.StoryCategories.CountAsync(join => join.StoryId == storyId));
        Assert.Equal(tags,
            await db.StoryTags.CountAsync(join => join.StoryId == storyId));
    }

    private static async Task<StoryResponse> CreateStory(
        HttpClient client,
        CreateStoryRequest request)
    {
        var response = await client.PostAsJsonAsync(
            "/api/v1/creator/stories", request, Json);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<StoryResponse>(Json))!;
    }

    private static async Task<StoryResponse> UpdateStory(
        HttpClient client,
        Guid storyId,
        UpdateStoryRequest request)
    {
        var response = await client.PutAsJsonAsync(
            $"/api/v1/creator/stories/{storyId}", request, Json);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<StoryResponse>(Json))!;
    }

    private static async Task<StoryResponse> Transition(
        HttpClient client,
        Guid storyId,
        string transition)
    {
        var response = await client.PostAsync(
            $"/api/v1/creator/stories/{storyId}/{transition}", null);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<StoryResponse>(Json))!;
    }

    private async Task VerifyRefreshRotationAndLogout(string originalRefreshToken)
    {
        var client = fixture.RequireFactory().CreateClient();
        var refresh = await client.PostAsJsonAsync(
            "/api/v1/auth/refresh",
            new RefreshTokenRequest(originalRefreshToken),
            Json);
        refresh.EnsureSuccessStatusCode();
        var rotated = await refresh.Content.ReadFromJsonAsync<TokenResponse>(Json);

        var reusedOriginal = await client.PostAsJsonAsync(
            "/api/v1/auth/refresh",
            new RefreshTokenRequest(originalRefreshToken),
            Json);
        Assert.Equal(HttpStatusCode.Unauthorized, reusedOriginal.StatusCode);

        var logout = await client.PostAsJsonAsync(
            "/api/v1/auth/logout",
            new LogoutRequest(rotated!.RefreshToken),
            Json);
        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);

        var reusedRotated = await client.PostAsJsonAsync(
            "/api/v1/auth/refresh",
            new RefreshTokenRequest(rotated.RefreshToken),
            Json);
        Assert.Equal(HttpStatusCode.Unauthorized, reusedRotated.StatusCode);
    }

    private async Task VerifyOpenApiAndScalarMetadata()
    {
        var client = fixture.RequireFactory().CreateClient();
        var openApiResponse = await client.GetAsync("/openapi/v1.json");
        openApiResponse.EnsureSuccessStatusCode();
        using var openApi = JsonDocument.Parse(await openApiResponse.Content.ReadAsStringAsync());
        var root = openApi.RootElement;
        var bearer = root.GetProperty("components").GetProperty("securitySchemes")
            .GetProperty("Bearer");
        Assert.Equal("http", bearer.GetProperty("type").GetString());
        Assert.Equal("bearer", bearer.GetProperty("scheme").GetString());

        var paths = root.GetProperty("paths");
        var expectedStoryPaths = new[]
        {
            "/api/v1/creator/stories",
            "/api/v1/creator/stories/{storyId}",
            "/api/v1/creator/stories/{storyId}/publish",
            "/api/v1/creator/stories/{storyId}/archive",
            "/api/v1/creator/stories/{storyId}/restore",
            "/api/v1/stories",
            "/api/v1/stories/{creatorSlug}/{storySlug}"
        };
        Assert.All(expectedStoryPaths, path => Assert.True(paths.TryGetProperty(path, out _), path));
        Assert.True(paths.TryGetProperty("/api/v1/users/me/profile", out var profilePath));
        AssertBearerRequired(profilePath.GetProperty("put"));
        AssertBearerRequired(paths.GetProperty("/api/v1/creator/stories").GetProperty("post"));
        AssertNoSecurity(paths.GetProperty("/api/v1/stories").GetProperty("get"));
        AssertNoSecurity(paths.GetProperty("/api/v1/auth/refresh").GetProperty("post"));
        AssertNoSecurity(paths.GetProperty("/api/v1/dev/auth/social-sign-in").GetProperty("post"));

        var scalar = await client.GetStringAsync("/scalar/v1");
        Assert.Contains("persistAuth", scalar, StringComparison.Ordinal);
        Assert.Contains("Bearer", scalar, StringComparison.Ordinal);
    }

    private static void AssertBearerRequired(JsonElement operation)
    {
        Assert.Contains(operation.GetProperty("security").EnumerateArray(), requirement =>
            requirement.TryGetProperty("Bearer", out _));
    }

    private static void AssertNoSecurity(JsonElement operation) =>
        Assert.False(operation.TryGetProperty("security", out _));
}
