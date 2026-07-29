using NovelVerse.Application.Features.Identity.Requests;
using NovelVerse.Application.Features.Identity.Responses;

namespace NovelVerse.Application.Features.Identity.Interfaces;

public interface IUserService
{
    Task<DevelopmentSignInResponse> DevelopmentSocialSignInAsync(DevelopmentSocialSignInRequest request, CancellationToken cancellationToken);
    Task<TokenResponse> RefreshAsync(RefreshTokenRequest request, CancellationToken cancellationToken);
    Task LogoutAsync(LogoutRequest request, CancellationToken cancellationToken);
    Task<CurrentUserResponse> GetCurrentAsync(Guid userId, CancellationToken cancellationToken);
    Task<CurrentUserResponse> UpdateProfileAsync(
        Guid userId,
        UpdateUserProfileRequest request,
        CancellationToken cancellationToken);
    Task SetDevelopmentRoleAsync(Guid userId, NovelVerse.Domain.Enums.UserRole role, CancellationToken cancellationToken);
}
