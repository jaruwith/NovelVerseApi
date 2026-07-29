using System.Net;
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
public sealed class StoryModuleTests(PostgreSqlIdentityFixture fixture):IClassFixture<PostgreSqlIdentityFixture>
{
 private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseUpper) } };
 [Fact] public async Task ActiveCompleteCreator_CreatesDraft_WithDefaults_AndNumericSlug()
 {var(client,user)=await Creator();var category=await Category();var one=await Post(client,new CreateStoryRequest("My Story",CategoryIds:[category]));var two=await Post(client,new CreateStoryRequest("My Story",CategoryIds:[category]));var three=await Post(client,new CreateStoryRequest("My Story",CategoryIds:[category]));Assert.Equal(StoryStatus.Draft,one.Status);Assert.Equal(StoryVisibility.Public,one.Visibility);Assert.Equal(ContentRating.General,one.ContentRating);Assert.Equal("th",one.LanguageCode);Assert.Equal("my-story",one.Slug);Assert.Equal("my-story-2",two.Slug);Assert.Equal("my-story-3",three.Slug);Assert.NotEqual(Guid.Empty,user);}

 [Fact] public async Task DraftSlugMayChange_ButPublishedSlugMayNotChange()
 {var(client,_)=await Creator();var category=await Category();var draft=await Post(client,new CreateStoryRequest("Editable",Synopsis:"Ready",CategoryIds:[category]));var changed=await Put(client,draft.Id,new UpdateStoryRequest("Editable","editable-new","Ready","th",StoryVisibility.Public,ContentRating.General,null,[category],[]));Assert.Equal("editable-new",changed.Slug);await Send(client,HttpMethod.Post,$"/api/v1/creator/stories/{draft.Id}/publish");var response=await client.PutAsJsonAsync($"/api/v1/creator/stories/{draft.Id}",new UpdateStoryRequest("Editable","forbidden-change","Ready","th",StoryVisibility.Public,ContentRating.General,null,[category],[]),Json);Assert.Equal(HttpStatusCode.Conflict,response.StatusCode);using var problem=JsonDocument.Parse(await response.Content.ReadAsStringAsync());Assert.Equal("conflict",problem.RootElement.GetProperty("errorCode").GetString());}

 [Fact] public async Task CreatorOwnership_IsConcealed_AndDeleteIsSoft()
 {var(owner,_)=await Creator();var(other,_)=await Creator();var story=await Post(owner,new CreateStoryRequest("Private Draft"));Assert.Equal(HttpStatusCode.NotFound,(await other.GetAsync($"/api/v1/creator/stories/{story.Id}")).StatusCode);Assert.Equal(HttpStatusCode.NoContent,(await owner.DeleteAsync($"/api/v1/creator/stories/{story.Id}")).StatusCode);Assert.Equal(HttpStatusCode.NotFound,(await owner.GetAsync($"/api/v1/creator/stories/{story.Id}")).StatusCode);Assert.Equal(HttpStatusCode.NotFound,(await owner.GetAsync($"/api/v1/stories/creator-{story.CreatorHash()}/{story.Slug}")).StatusCode);}

 [Fact] public async Task PublishArchiveRestore_EnforcesTransitions_AndPublicVisibility()
 {var(client,_)=await Creator();var category=await Category();var draft=await Post(client,new CreateStoryRequest("Lifecycle",Synopsis:"Ready",CategoryIds:[category]));var published=await Send(client,HttpMethod.Post,$"/api/v1/creator/stories/{draft.Id}/publish");Assert.Equal(StoryStatus.Published,published.Status);Assert.NotNull(published.PublishedAt);var list=await client.GetFromJsonAsync<NovelVerse.Application.Common.Pagination.PagedResponse<PublicStoryResponse>>("/api/v1/stories",Json);Assert.DoesNotContain(list!.Items,x=>x.Id==draft.Id);var archived=await Send(client,HttpMethod.Post,$"/api/v1/creator/stories/{draft.Id}/archive");Assert.Equal(StoryStatus.Archived,archived.Status);Assert.Equal(HttpStatusCode.NotFound,(await client.GetAsync($"/api/v1/stories/creator-{draft.CreatorHash()}/{draft.Slug}")).StatusCode);var restored=await Send(client,HttpMethod.Post,$"/api/v1/creator/stories/{draft.Id}/restore");Assert.Equal(StoryStatus.Draft,restored.Status);Assert.Null(restored.PublishedAt);Assert.Equal(HttpStatusCode.Conflict,(await client.PostAsync($"/api/v1/creator/stories/{draft.Id}/archive",null)).StatusCode);}

 [Fact] public async Task PublishRequiresSynopsisAndCategory_AndLimitsAreValidated()
 {var(client,_)=await Creator();var draft=await Post(client,new CreateStoryRequest("Invalid Publish"));var response=await client.PostAsync($"/api/v1/creator/stories/{draft.Id}/publish",null);Assert.Equal(HttpStatusCode.BadRequest,response.StatusCode);var tooMany=await client.PostAsJsonAsync("/api/v1/creator/stories",new CreateStoryRequest("Too many",CategoryIds:[Guid.NewGuid(),Guid.NewGuid(),Guid.NewGuid(),Guid.NewGuid()]));Assert.Equal(HttpStatusCode.BadRequest,tooMany.StatusCode);var tags=Enumerable.Range(1,11).Select(x=>$"tag{x}").ToArray();Assert.Equal(HttpStatusCode.BadRequest,(await client.PostAsJsonAsync("/api/v1/creator/stories",new CreateStoryRequest("Tags",Tags:tags))).StatusCode);}

 [Fact] public async Task TagsNormalizeAndReuse_AndUnlistedIsDirectOnly()
 {var(client,_)=await Creator();var category=await Category();var a=await Post(client,new CreateStoryRequest("First Unique",Synopsis:"x",Visibility:StoryVisibility.Unlisted,CategoryIds:[category],Tags:["  Magic "]));var b=await Post(client,new CreateStoryRequest("Second Unique",Synopsis:"x",CategoryIds:[category],Tags:["magic"]));await Send(client,HttpMethod.Post,$"/api/v1/creator/stories/{a.Id}/publish");await Send(client,HttpMethod.Post,$"/api/v1/creator/stories/{b.Id}/publish");await using var scope=fixture.RequireFactory().Services.CreateAsyncScope();var db=scope.ServiceProvider.GetRequiredService<NovelVerseDbContext>();Assert.Equal(1,await db.Tags.CountAsync(x=>x.NormalizedName=="magic"));var list=await client.GetFromJsonAsync<NovelVerse.Application.Common.Pagination.PagedResponse<PublicStoryResponse>>("/api/v1/stories?page=1&pageSize=1",Json);Assert.DoesNotContain(list!.Items,x=>x.Id==a.Id);Assert.DoesNotContain(list.Items,x=>x.Id==b.Id);Assert.Equal(1,list.PageSize);}

 [Fact] public async Task IncompleteOrInactiveCreatorCannotCreate()
 {var sign=await SignIn();var client=Client(sign.Tokens.AccessToken);Assert.Equal(HttpStatusCode.Forbidden,(await client.PostAsJsonAsync("/api/v1/creator/stories",new CreateStoryRequest("No"))).StatusCode);await Activate(sign.User.Id,false);Assert.Equal(HttpStatusCode.BadRequest,(await client.PostAsJsonAsync("/api/v1/creator/stories",new CreateStoryRequest("No slug"))).StatusCode);}

 [Fact] public async Task CategorySeedExists(){var client=fixture.RequireFactory().CreateClient();var categories=await client.GetFromJsonAsync<CategoryResponse[]>("/api/v1/categories");Assert.Equal(10,categories!.Length);Assert.Contains(categories,x=>x.Slug=="science-fiction");}

 private async Task<(HttpClient,Guid)> Creator(){var s=await SignIn();await Activate(s.User.Id,true);return(Client(s.Tokens.AccessToken),s.User.Id);}
 private HttpClient Client(string token){var c=fixture.RequireFactory().CreateClient();c.DefaultRequestHeaders.Authorization=new AuthenticationHeaderValue("Bearer",token);return c;}
 private async Task<NovelVerse.Application.Features.Identity.Responses.DevelopmentSignInResponse> SignIn(){await using var scope=fixture.RequireFactory().Services.CreateAsyncScope();return await scope.ServiceProvider.GetRequiredService<IUserService>().DevelopmentSocialSignInAsync(new(SocialProvider.Google,Guid.NewGuid().ToString(),$"{Guid.NewGuid()}@test.local","Creator"),CancellationToken.None);}
 private async Task Activate(Guid id,bool slug){await using var scope=fixture.RequireFactory().Services.CreateAsyncScope();var db=scope.ServiceProvider.GetRequiredService<NovelVerseDbContext>();var docs=await db.LegalDocuments.Where(x=>x.IsActive&&x.IsRequired).Select(x=>x.Id).ToArrayAsync();await scope.ServiceProvider.GetRequiredService<ILegalDocumentService>().AcceptAsync(id,new(docs,AcceptanceSource.Development),CancellationToken.None);if(slug)await db.UserProfiles.Where(x=>x.UserId==id).ExecuteUpdateAsync(x=>x.SetProperty(p=>p.CreatorSlug,$"creator-{id:N}"));}
 private async Task<Guid> Category(){await using var scope=fixture.RequireFactory().Services.CreateAsyncScope();return await scope.ServiceProvider.GetRequiredService<NovelVerseDbContext>().Categories.Select(x=>x.Id).FirstAsync();}
 private static async Task<StoryResponse> Post(HttpClient c,CreateStoryRequest r){var response=await c.PostAsJsonAsync("/api/v1/creator/stories",r,Json);response.EnsureSuccessStatusCode();return (await response.Content.ReadFromJsonAsync<StoryResponse>(Json))!;}
 private static async Task<StoryResponse> Put(HttpClient c,Guid id,UpdateStoryRequest r){var response=await c.PutAsJsonAsync($"/api/v1/creator/stories/{id}",r,Json);response.EnsureSuccessStatusCode();return (await response.Content.ReadFromJsonAsync<StoryResponse>(Json))!;}
 private static async Task<StoryResponse> Send(HttpClient c,HttpMethod m,string url){var response=await c.SendAsync(new(m,url));response.EnsureSuccessStatusCode();return(await response.Content.ReadFromJsonAsync<StoryResponse>(Json))!;}
}
file static class StoryTestExtensions { public static string CreatorHash(this StoryResponse story)=>story.Id.ToString("N"); }
