using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NovelVerse.Application.Common.Exceptions;
using NovelVerse.Application.Features.Identity.Interfaces;
using NovelVerse.Application.Features.Identity.Requests;
using NovelVerse.Application.Features.Identity.Responses;
using NovelVerse.Domain.Entities;
using NovelVerse.Domain.Enums;
using NovelVerse.Infrastructure.Persistence;

namespace NovelVerse.Api.Tests.Identity;

public sealed class IdentityFoundationTests(PostgreSqlIdentityFixture fixture) : IClassFixture<PostgreSqlIdentityFixture>
{
    [Fact]
    public async Task FirstSignIn_CreatesPendingUserProfileIdentity_AndHashesRefreshToken()
    {
        if (!fixture.IsAvailable) return;
        var result = await SignIn("first", "first@example.test");
        await using var scope = fixture.RequireFactory().Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<NovelVerseDbContext>();

        Assert.Equal(UserStatus.PendingLegalAcceptance, result.User.Status);
        Assert.Equal(1, await db.Users.CountAsync(x => x.Id == result.User.Id));
        Assert.Equal(1, await db.UserProfiles.CountAsync(x => x.UserId == result.User.Id));
        Assert.Equal(1, await db.SocialIdentities.CountAsync(x => x.UserId == result.User.Id));
        var stored = await db.RefreshTokens.SingleAsync(x => x.UserId == result.User.Id);
        Assert.NotEqual(result.Tokens.RefreshToken, stored.TokenHash);
        Assert.Equal(64, stored.TokenHash.Length);
    }

    [Fact]
    public async Task RepeatSubject_ReturnsExistingUser_WithoutDuplicateIdentity()
    {
        if (!fixture.IsAvailable) return;
        var first = await SignIn("repeat", "repeat@example.test");
        var second = await SignIn("repeat", "changed@example.test");
        Assert.Equal(first.User.Id, second.User.Id);
        await using var scope = fixture.RequireFactory().Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<NovelVerseDbContext>();
        Assert.Equal(1, await db.SocialIdentities.CountAsync(x => x.ProviderSubject == "repeat"));
    }

    [Fact]
    public async Task SameVerifiedEmail_CanLinkGoogleAndFacebookToOneUser()
    {
        if (!fixture.IsAvailable) return;
        var google = await SignIn("multi-google", "multi@example.test", SocialProvider.Google);
        var facebook = await SignIn("multi-facebook", "multi@example.test", SocialProvider.Facebook);
        Assert.Equal(google.User.Id, facebook.User.Id);
        await using var scope = fixture.RequireFactory().Services.CreateAsyncScope();
        Assert.Equal(2, await scope.ServiceProvider.GetRequiredService<NovelVerseDbContext>()
            .SocialIdentities.CountAsync(x => x.UserId == google.User.Id));
    }

    [Theory]
    [InlineData(true, false, UserStatus.PendingLegalAcceptance)]
    [InlineData(false, true, UserStatus.PendingLegalAcceptance)]
    [InlineData(true, true, UserStatus.Active)]
    public async Task CurrentRequiredAcceptance_ControlsActivation(bool terms, bool privacy, UserStatus expected)
    {
        if (!fixture.IsAvailable) return;
        var signIn = await SignIn($"legal-{Guid.NewGuid()}", $"legal-{Guid.NewGuid()}@example.test");
        var docs = await CurrentDocuments();
        var ids = docs.Where(x => (terms && x.DocumentType == LegalDocumentType.TermsOfService) ||
                                  (privacy && x.DocumentType == LegalDocumentType.PrivacyNotice)).Select(x => x.Id).ToArray();
        await using var scope = fixture.RequireFactory().Services.CreateAsyncScope();
        var result = await scope.ServiceProvider.GetRequiredService<ILegalDocumentService>()
            .AcceptAsync(signIn.User.Id, new AcceptLegalDocumentsRequest(ids, AcceptanceSource.Development), CancellationToken.None);
        Assert.Equal(expected, result.Status);
    }

    [Fact]
    public async Task InactiveOldDocument_DoesNotSatisfyActivation()
    {
        if (!fixture.IsAvailable) return;
        var signIn = await SignIn($"old-{Guid.NewGuid()}", $"old-{Guid.NewGuid()}@example.test");
        var old = new LegalDocument(Guid.NewGuid(), LegalDocumentType.TermsOfService, "old-0.9", "Old", "Old", true, false, DateTimeOffset.UtcNow.AddYears(-1), DateTimeOffset.UtcNow.AddYears(-1));
        await using (var setup = fixture.RequireFactory().Services.CreateAsyncScope())
        {
            var db = setup.ServiceProvider.GetRequiredService<NovelVerseDbContext>();
            db.LegalDocuments.Add(old); await db.SaveChangesAsync();
        }
        await using var scope = fixture.RequireFactory().Services.CreateAsyncScope();
        await Assert.ThrowsAsync<ValidationException>(() => scope.ServiceProvider.GetRequiredService<ILegalDocumentService>()
            .AcceptAsync(signIn.User.Id, new AcceptLegalDocumentsRequest([old.Id], AcceptanceSource.Development), CancellationToken.None));
    }

    [Fact]
    public async Task Acceptance_CannotBeDuplicated()
    {
        if (!fixture.IsAvailable) return;
        var signIn = await SignIn($"duplicate-{Guid.NewGuid()}", $"duplicate-{Guid.NewGuid()}@example.test");
        var terms = (await CurrentDocuments()).Single(x => x.DocumentType == LegalDocumentType.TermsOfService);
        await using var scope = fixture.RequireFactory().Services.CreateAsyncScope();
        var service = scope.ServiceProvider.GetRequiredService<ILegalDocumentService>();
        var request = new AcceptLegalDocumentsRequest([terms.Id], AcceptanceSource.Development);
        await service.AcceptAsync(signIn.User.Id, request, CancellationToken.None);
        await Assert.ThrowsAsync<ConflictException>(() => service.AcceptAsync(signIn.User.Id, request, CancellationToken.None));
    }

    [Fact]
    public void Acceptance_HasNoPublicMutationSurface()
    {
        Assert.All(typeof(UserLegalAcceptance).GetProperties(), property => Assert.True(property.SetMethod is null || property.SetMethod.IsPrivate));
        Assert.DoesNotContain(typeof(UserLegalAcceptance).GetMethods(), method =>
            method.DeclaringType == typeof(UserLegalAcceptance) && method.Name.StartsWith("Set", StringComparison.Ordinal));
    }

    [Fact]
    public async Task UsersMe_RejectsMissingAndInvalidToken_ButAcceptsValidJwt()
    {
        if (!fixture.IsAvailable) return;
        var client = fixture.RequireFactory().CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/v1/users/me")).StatusCode);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "invalid.jwt.value");
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/v1/users/me")).StatusCode);
        var signIn = await SignIn($"jwt-{Guid.NewGuid()}", $"jwt-{Guid.NewGuid()}@example.test");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", signIn.Tokens.AccessToken);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/v1/users/me")).StatusCode);
    }

    [Fact]
    public async Task Refresh_RotatesAndRevokesPriorToken_AndLogoutRevokesReplacement()
    {
        if (!fixture.IsAvailable) return;
        var signIn = await SignIn($"refresh-{Guid.NewGuid()}", $"refresh-{Guid.NewGuid()}@example.test");
        TokenResponse rotated;
        await using (var scope = fixture.RequireFactory().Services.CreateAsyncScope())
        {
            var service = scope.ServiceProvider.GetRequiredService<IUserService>();
            rotated = await service.RefreshAsync(new RefreshTokenRequest(signIn.Tokens.RefreshToken), CancellationToken.None);
            await service.LogoutAsync(new LogoutRequest(rotated.RefreshToken), CancellationToken.None);
        }
        await using var verify = fixture.RequireFactory().Services.CreateAsyncScope();
        var tokens = await verify.ServiceProvider.GetRequiredService<NovelVerseDbContext>().RefreshTokens
            .Where(x => x.UserId == signIn.User.Id).OrderBy(x => x.CreatedAt).ToArrayAsync();
        Assert.Equal(2, tokens.Length);
        Assert.NotNull(tokens[0].RevokedAt); Assert.Equal(tokens[1].Id, tokens[0].ReplacedByTokenId);
        Assert.NotNull(tokens[1].RevokedAt);
    }

    [Fact]
    public async Task DevelopmentRoute_IsNotMappedInProduction()
    {
        await using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Production");
            builder.UseSetting("ConnectionStrings:NovelVerse",
                "Host=production-test.invalid;Database=novelverse;Username=novelverse_runtime;Password=production-test-only;SSL Mode=VerifyFull;Maximum Pool Size=30");
            builder.UseSetting("Jwt:SigningKey", "production-test-only-signing-key-with-at-least-32-characters");
            builder.UseSetting("Notifications:Cursor:CurrentKeyId", "production-test");
            builder.UseSetting("Notifications:Cursor:CurrentKeyBase64", "cHJvZHVjdGlvbi10ZXN0LWN1cnNvci1rZXktd2l0aC0zMi1ieXRlcw==");
            builder.UseSetting("Notifications:Worker:Enabled", "false");
            builder.UseSetting("Deployment:ExpectedRuntimeMaxPoolSize", "30");
            builder.ConfigureLogging(logging => logging.ClearProviders());
        });
        using var response = await factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false })
            .PostAsJsonAsync("/api/v1/dev/auth/social-sign-in", new { });
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public void IdentitySchema_HasNoPasswordProperties()
    {
        var names = new[] { typeof(User), typeof(UserProfile), typeof(SocialIdentity), typeof(RefreshToken) }
            .SelectMany(type => type.GetProperties()).Select(property => property.Name);
        Assert.DoesNotContain(names, name => name.Contains("password", StringComparison.OrdinalIgnoreCase));
    }

    private async Task<DevelopmentSignInResponse> SignIn(string subject, string email, SocialProvider provider = SocialProvider.Google)
    {
        await using var scope = fixture.RequireFactory().Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IUserService>().DevelopmentSocialSignInAsync(
            new DevelopmentSocialSignInRequest(provider, subject, email, "Test User"), CancellationToken.None);
    }

    private async Task<IReadOnlyCollection<LegalDocumentResponse>> CurrentDocuments()
    {
        await using var scope = fixture.RequireFactory().Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<ILegalDocumentService>().GetCurrentAsync(CancellationToken.None);
    }
}
