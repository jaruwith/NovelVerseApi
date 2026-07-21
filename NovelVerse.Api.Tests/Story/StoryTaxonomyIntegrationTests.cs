using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NovelVerse.Api.Tests.Identity;
using NovelVerse.Application.Features.Identity.Interfaces;
using NovelVerse.Application.Features.Identity.Requests;
using NovelVerse.Application.Features.Story.Requests;
using NovelVerse.Application.Features.Story.Responses;
using NovelVerse.Domain.Enums;
using NovelVerse.Infrastructure.Persistence;

namespace NovelVerse.Api.Tests.Story;

public sealed class StoryTaxonomyIntegrationTests(PostgreSqlIdentityFixture fixture)
    : IClassFixture<PostgreSqlIdentityFixture>
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseUpper) }
    };

    [Fact]
    public async Task CreateUpdateAndDetailsContainOneEntryPerTaxonomyJoin()
    {
        var (client, userId, creatorSlug) = await CreateActiveCreator();
        var categoryId = (await CategoryIds(1)).Single();
        var created = await CreateStory(client, new CreateStoryRequest(
            "Taxonomy Integrity",
            Synopsis: "Ready",
            CategoryIds: [categoryId],
            Tags: ["alpha-integrity", "beta-integrity"]));

        Assert.Single(created.Categories);
        Assert.Equal(categoryId, created.Categories.Single().Id);
        Assert.Equal(2, created.Tags.Count);
        Assert.Equal(2, created.Tags.Select(tag => tag.Id).Distinct().Count());
        await AssertJoinCounts(created.Id, 1, 2);

        var updated = await UpdateStory(client, created.Id, new UpdateStoryRequest(
            created.Title,
            created.Slug,
            created.Synopsis,
            created.LanguageCode,
            created.Visibility,
            created.ContentRating,
            created.CoverMediaAssetId,
            [categoryId],
            ["alpha-integrity", "beta-integrity"]));

        Assert.Single(updated.Categories);
        Assert.Equal(2, updated.Tags.Count);
        Assert.Equal(created.Tags.Select(tag => tag.Id).Order(), updated.Tags.Select(tag => tag.Id).Order());
        await AssertJoinCounts(created.Id, 1, 2);

        var creatorDetail = await client.GetFromJsonAsync<StoryResponse>(
            $"/api/v1/creator/stories/{created.Id}", Json);
        Assert.Single(creatorDetail!.Categories);
        Assert.Equal(2, creatorDetail.Tags.Count);

        await Send(client, HttpMethod.Post, $"/api/v1/creator/stories/{created.Id}/publish");
        var publicDetail = await client.GetFromJsonAsync<PublicStoryResponse>(
            $"/api/v1/stories/{creatorSlug}/{created.Slug}", Json);
        Assert.Single(publicDetail!.Categories);
        Assert.Equal(2, publicDetail.Tags.Count);
        Assert.Equal(2, publicDetail.Tags.Select(tag => tag.Id).Distinct().Count());
        Assert.NotEqual(Guid.Empty, userId);
    }

    [Fact]
    public async Task UpdateReplacesObsoleteJoinsAndRetainsReusableTag()
    {
        var (client, _, _) = await CreateActiveCreator();
        var categories = await CategoryIds(2);
        var created = await CreateStory(client, new CreateStoryRequest(
            "Taxonomy Replacement",
            CategoryIds: [categories[0]],
            Tags: ["retained-tag", "removed-tag"]));
        var retainedTagId = created.Tags.Single(tag => tag.Name == "retained-tag").Id;

        var updated = await UpdateStory(client, created.Id, new UpdateStoryRequest(
            created.Title,
            created.Slug,
            created.Synopsis,
            created.LanguageCode,
            created.Visibility,
            created.ContentRating,
            created.CoverMediaAssetId,
            [categories[1]],
            ["retained-tag", "replacement-tag"]));

        Assert.Equal([categories[1]], updated.Categories.Select(category => category.Id));
        Assert.Equal(2, updated.Tags.Count);
        Assert.Contains(updated.Tags, tag => tag.Id == retainedTagId);
        Assert.DoesNotContain(updated.Tags, tag => tag.Name == "removed-tag");
        await AssertJoinCounts(created.Id, 1, 2);
    }

    private async Task<(HttpClient Client, Guid UserId, string CreatorSlug)> CreateActiveCreator()
    {
        await using var scope = fixture.RequireFactory().Services.CreateAsyncScope();
        var signIn = await scope.ServiceProvider.GetRequiredService<IUserService>()
            .DevelopmentSocialSignInAsync(
                new DevelopmentSocialSignInRequest(
                    SocialProvider.Google,
                    Guid.NewGuid().ToString(),
                    $"{Guid.NewGuid()}@taxonomy.test",
                    "Taxonomy Tester"),
                CancellationToken.None);
        var db = scope.ServiceProvider.GetRequiredService<NovelVerseDbContext>();
        var requiredDocumentIds = await db.LegalDocuments
            .Where(document => document.IsActive && document.IsRequired)
            .Select(document => document.Id)
            .ToArrayAsync();
        await scope.ServiceProvider.GetRequiredService<ILegalDocumentService>().AcceptAsync(
            signIn.User.Id,
            new AcceptLegalDocumentsRequest(requiredDocumentIds, AcceptanceSource.Development),
            CancellationToken.None);
        var creatorSlug = $"taxonomy-{signIn.User.Id:N}";
        await db.UserProfiles
            .Where(profile => profile.UserId == signIn.User.Id)
            .ExecuteUpdateAsync(update => update.SetProperty(
                profile => profile.CreatorSlug, creatorSlug));

        var client = fixture.RequireFactory().CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", signIn.Tokens.AccessToken);
        return (client, signIn.User.Id, creatorSlug);
    }

    private async Task<Guid[]> CategoryIds(int count)
    {
        await using var scope = fixture.RequireFactory().Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<NovelVerseDbContext>()
            .Categories.OrderBy(category => category.SortOrder)
            .Select(category => category.Id)
            .Take(count)
            .ToArrayAsync();
    }

    private async Task AssertJoinCounts(Guid storyId, int categories, int tags)
    {
        await using var scope = fixture.RequireFactory().Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<NovelVerseDbContext>();
        Assert.Equal(categories, await db.StoryCategories.CountAsync(join => join.StoryId == storyId));
        Assert.Equal(tags, await db.StoryTags.CountAsync(join => join.StoryId == storyId));
    }

    private static async Task<StoryResponse> CreateStory(
        HttpClient client,
        CreateStoryRequest request)
    {
        var response = await client.PostAsJsonAsync("/api/v1/creator/stories", request, Json);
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

    private static async Task Send(HttpClient client, HttpMethod method, string url)
    {
        using var response = await client.SendAsync(new HttpRequestMessage(method, url));
        response.EnsureSuccessStatusCode();
    }
}
