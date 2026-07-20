using NovelVerse.Application.Features.Identity.DTO;
using NovelVerse.Domain.Entities;

namespace NovelVerse.Application.Features.Identity.Interfaces;

public interface ITokenService
{
    TokenPair CreateTokenPair(User user);
    string HashRefreshToken(string refreshToken);
}
