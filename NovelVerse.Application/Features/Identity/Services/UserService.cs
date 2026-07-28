using System.Net.Mail;
using System.Text.RegularExpressions;
using NovelVerse.Application.Common.Exceptions;
using NovelVerse.Application.Features.Identity.Interfaces;
using NovelVerse.Application.Features.Identity.Requests;
using NovelVerse.Application.Features.Identity.Responses;
using NovelVerse.Domain.Entities;
using NovelVerse.Domain.Enums;

namespace NovelVerse.Application.Features.Identity.Services;

public sealed class UserService(
    IUserQuery userQuery,
    IRefreshTokenQuery refreshTokenQuery,
    ITokenService tokenService,
    IIdentityUnitOfWork unitOfWork) : IUserService
{
    private const int MaxDisplayNameLength = 100;
    private const int MaxCreatorSlugLength = 100;
    private static readonly Regex CreatorSlugPattern = new(
        "^[a-z0-9]+(?:-[a-z0-9]+)*$",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    public Task<DevelopmentSignInResponse> DevelopmentSocialSignInAsync(
        DevelopmentSocialSignInRequest request,
        CancellationToken cancellationToken)
    {
        ValidateDevelopmentSignIn(request);
        var email = request.Email.Trim().ToLowerInvariant();
        var subject = request.ProviderSubject.Trim();
        var displayName = request.DisplayName.Trim();

        return unitOfWork.ExecuteAsync(async ct =>
        {
            var now = DateTimeOffset.UtcNow;
            var identity = await userQuery.FindIdentityAsync(request.Provider, subject, ct);
            User user;
            UserProfile? createdProfile = null;

            if (identity is not null)
            {
                identity.RecordLogin(now);
                user = await userQuery.FindAsync(identity.UserId, ct)
                    ?? throw new NotFoundException("The user linked to this social identity was not found.");
            }
            else
            {
                var existingUser = await userQuery.FindByVerifiedEmailAsync(email, ct);
                user = existingUser ?? new User(Guid.NewGuid(), now);
                if (existingUser is null)
                {
                    userQuery.Add(user);
                    createdProfile = new UserProfile(Guid.NewGuid(), user.Id, displayName, now);
                    userQuery.Add(createdProfile);
                }

                userQuery.Add(new SocialIdentity(Guid.NewGuid(), user.Id, request.Provider, subject, email, true, now));
            }

            var profile = createdProfile ?? await userQuery.FindProfileAsync(user.Id, ct)
                ?? throw new NotFoundException("The user profile was not found.");
            var pair = tokenService.CreateTokenPair(user);
            refreshTokenQuery.Add(new RefreshToken(Guid.NewGuid(), user.Id,
                tokenService.HashRefreshToken(pair.RefreshToken), pair.RefreshTokenExpiresAt, now));

            return new DevelopmentSignInResponse(ToCurrentUser(user, profile), ToTokenResponse(pair));
        }, cancellationToken);
    }

    public Task<TokenResponse> RefreshAsync(RefreshTokenRequest request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.RefreshToken))
            throw new ValidationException("A refresh token is required.");

        return unitOfWork.ExecuteAsync(async ct =>
        {
            var now = DateTimeOffset.UtcNow;
            var current = await refreshTokenQuery.FindByHashAsync(tokenService.HashRefreshToken(request.RefreshToken), ct);
            if (current is null || !current.IsUsable(now))
                throw new UnauthorizedAccessException("The refresh token is invalid or expired.");

            var user = await userQuery.FindAsync(current.UserId, ct)
                ?? throw new UnauthorizedAccessException("The refresh token is invalid.");
            var pair = tokenService.CreateTokenPair(user);
            var replacement = new RefreshToken(Guid.NewGuid(), user.Id,
                tokenService.HashRefreshToken(pair.RefreshToken), pair.RefreshTokenExpiresAt, now);
            current.Revoke(now, replacement.Id);
            refreshTokenQuery.Add(replacement);
            return ToTokenResponse(pair);
        }, cancellationToken);
    }

    public Task LogoutAsync(LogoutRequest request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.RefreshToken))
            throw new ValidationException("A refresh token is required.");

        return unitOfWork.ExecuteAsync(async ct =>
        {
            var token = await refreshTokenQuery.FindByHashAsync(tokenService.HashRefreshToken(request.RefreshToken), ct);
            token?.Revoke(DateTimeOffset.UtcNow);
            return true;
        }, cancellationToken);
    }

    public async Task<CurrentUserResponse> GetCurrentAsync(Guid userId, CancellationToken cancellationToken)
    {
        var user = await userQuery.FindAsync(userId, cancellationToken)
            ?? throw new NotFoundException("The current user was not found.");
        var profile = await userQuery.FindProfileAsync(userId, cancellationToken)
            ?? throw new NotFoundException("The current user profile was not found.");
        return ToCurrentUser(user, profile);
    }

    public Task<CurrentUserResponse> UpdateProfileAsync(
        Guid userId,
        UpdateUserProfileRequest request,
        CancellationToken cancellationToken)
    {
        ValidateProfile(request);
        var displayName = request.DisplayName.Trim();
        var creatorSlug = request.CreatorSlug.Trim();

        return unitOfWork.ExecuteAsync(async ct =>
        {
            var user = await userQuery.FindAsync(userId, ct)
                ?? throw new NotFoundException("The current user was not found.");
            if (user.Status != UserStatus.Active)
            {
                throw new ForbiddenException("An ACTIVE user account is required.");
            }

            var profile = await userQuery.FindProfileAsync(userId, ct)
                ?? throw new NotFoundException("The current user profile was not found.");
            var slugChanged = !string.Equals(
                profile.CreatorSlug,
                creatorSlug,
                StringComparison.Ordinal);
            if (slugChanged && await userQuery.HasPublishedStoryAsync(userId, ct))
            {
                throw new ConflictException(
                    "Creator slug cannot be changed after the first story is published.");
            }
            if (slugChanged && await userQuery.CreatorSlugExistsAsync(creatorSlug, userId, ct))
            {
                throw new ConflictException("The supplied creator slug is already in use.");
            }

            profile.UpdateCreatorProfile(displayName, creatorSlug, DateTimeOffset.UtcNow);
            return ToCurrentUser(user, profile);
        }, cancellationToken);
    }

    public Task SetDevelopmentRoleAsync(Guid userId, UserRole role, CancellationToken cancellationToken) =>
        unitOfWork.ExecuteAsync(async ct =>
        {
            var user = await userQuery.FindAsync(userId, ct)
                ?? throw new NotFoundException("The user was not found.");
            user.SetRole(role, DateTimeOffset.UtcNow);
            return true;
        }, cancellationToken);

    private static void ValidateDevelopmentSignIn(DevelopmentSocialSignInRequest request)
    {
        var errors = new Dictionary<string, string[]>();
        if (string.IsNullOrWhiteSpace(request.ProviderSubject) || request.ProviderSubject.Length > 255)
            errors[nameof(request.ProviderSubject)] = ["ProviderSubject is required and must not exceed 255 characters."];
        if (string.IsNullOrWhiteSpace(request.DisplayName) || request.DisplayName.Length > 100)
            errors[nameof(request.DisplayName)] = ["DisplayName is required and must not exceed 100 characters."];
        try { _ = new MailAddress(request.Email); }
        catch { errors[nameof(request.Email)] = ["Email must be a valid email address."]; }
        if (errors.Count > 0) throw new ValidationException("Development sign-in input is invalid.", errors);
    }

    private static void ValidateProfile(UpdateUserProfileRequest request)
    {
        var errors = new Dictionary<string, string[]>();
        if (string.IsNullOrWhiteSpace(request.DisplayName) ||
            request.DisplayName.Trim().Length > MaxDisplayNameLength)
        {
            errors["displayName"] = ["DisplayName is required and must not exceed 100 characters."];
        }

        var creatorSlug = request.CreatorSlug?.Trim();
        if (string.IsNullOrWhiteSpace(creatorSlug) ||
            creatorSlug.Length > MaxCreatorSlugLength ||
            !CreatorSlugPattern.IsMatch(creatorSlug))
        {
            errors["creatorSlug"] =
                ["CreatorSlug is required and must be lowercase URL-safe kebab-case with at most 100 characters."];
        }

        if (errors.Count > 0)
        {
            throw new ValidationException("User profile input is invalid.", errors);
        }
    }

    private static CurrentUserResponse ToCurrentUser(User user, UserProfile profile) =>
        new(user.Id, user.Status, profile.DisplayName, profile.CreatorSlug, user.ActivatedAt, user.CreatedAt, user.Role);

    private static TokenResponse ToTokenResponse(DTO.TokenPair pair) =>
        new(pair.AccessToken, pair.AccessTokenExpiresAt, pair.RefreshToken, pair.RefreshTokenExpiresAt);
}
