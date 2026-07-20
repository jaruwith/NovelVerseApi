using Microsoft.EntityFrameworkCore;
using NovelVerse.Application.Features.Identity.Interfaces;
using NovelVerse.Domain.Entities;
using NovelVerse.Infrastructure.Persistence;

namespace NovelVerse.Infrastructure.Queries;

public sealed class RefreshTokenQuery(NovelVerseDbContext dbContext) : IRefreshTokenQuery
{
    public Task<RefreshToken?> FindByHashAsync(string tokenHash, CancellationToken ct) =>
        dbContext.RefreshTokens.SingleOrDefaultAsync(x => x.TokenHash == tokenHash, ct);
    public void Add(RefreshToken refreshToken) => dbContext.RefreshTokens.Add(refreshToken);
}
