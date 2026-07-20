using NovelVerse.Domain.Entities;

namespace NovelVerse.Application.Features.Identity.Interfaces;

public interface IRefreshTokenQuery
{
    Task<RefreshToken?> FindByHashAsync(string tokenHash, CancellationToken cancellationToken);
    void Add(RefreshToken refreshToken);
}
