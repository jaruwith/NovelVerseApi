namespace NovelVerse.Application.Features.Identity.Responses;

public sealed record DevelopmentSignInResponse(CurrentUserResponse User, TokenResponse Tokens);
