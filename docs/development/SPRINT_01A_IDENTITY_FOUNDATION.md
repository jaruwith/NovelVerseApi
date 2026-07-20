# Sprint 01A: Identity Foundation

## Objective and scope

Sprint 1A establishes PostgreSQL-backed social identity records, legal acceptance and activation, JWT access tokens, hashed rotating refresh tokens, and a Development-only simulated social sign-in. There is no password authentication and no real Google or Facebook OAuth exchange.

The request flow is Controller → Application Service → Application Query Interface → Infrastructure Query → EF Core `NovelVerseDbContext` → PostgreSQL 16. Application uses `IIdentityUnitOfWork` to make first sign-in, legal acceptance/activation, and refresh rotation atomic.

## Entities and tables

| Entity | Table |
| --- | --- |
| `User` | `users` |
| `UserProfile` | `user_profiles` |
| `SocialIdentity` | `social_identities` |
| `LegalDocument` | `legal_documents` |
| `UserLegalAcceptance` | `user_legal_acceptances` |
| `RefreshToken` | `refresh_tokens` |

All keys are UUIDs, database names are snake_case, and timestamps use `timestamptz`. Legal acceptances preserve `document_version` and expose no mutation operation. Refresh token plaintext is returned once and only its SHA-256 hash is persisted.

## Endpoints

- `POST /api/v1/dev/auth/social-sign-in` — Development only; simulated provider identity input, not OAuth.
- `POST /api/v1/auth/refresh`
- `POST /api/v1/auth/logout`
- `GET /api/v1/users/me`
- `GET /api/v1/legal-documents/current`
- `POST /api/v1/legal-acceptances`

The Development sign-in route accepts `GOOGLE` or `FACEBOOK` only as test labels. It is removed from controller discovery outside Development and must never be treated as provider verification.

## PostgreSQL and secrets

Run PostgreSQL 16 and provide configuration through User Secrets or environment variables. Do not place real values in `appsettings.json`.

```powershell
dotnet user-secrets init --project NovelVerse.Api
dotnet user-secrets set "ConnectionStrings:NovelVerse" "Host=localhost;Port=5432;Database=novelverse;Username=novelverse;Password=<local-password>" --project NovelVerse.Api
dotnet user-secrets set "Jwt:Issuer" "NovelVerse.Api" --project NovelVerse.Api
dotnet user-secrets set "Jwt:Audience" "NovelVerse.Client" --project NovelVerse.Api
dotnet user-secrets set "Jwt:SigningKey" "<cryptographically-random-secret-at-least-32-characters>" --project NovelVerse.Api
```

Equivalent environment variables are `ConnectionStrings__NovelVerse`, `Jwt__Issuer`, `Jwt__Audience`, `Jwt__SigningKey`, `Jwt__AccessTokenMinutes`, and `Jwt__RefreshTokenDays`.

## Migrations

Restore the repository-local EF tool, apply the migration, and run the API:

```powershell
dotnet tool restore
dotnet tool run dotnet-ef database update --project NovelVerse.Infrastructure --startup-project NovelVerse.Api
dotnet run --project NovelVerse.Api --launch-profile http
```

To add a later migration:

```powershell
dotnet tool run dotnet-ef migrations add <MigrationName> --project NovelVerse.Infrastructure --startup-project NovelVerse.Api --output-dir Persistence\Migrations
```

The `IdentityFoundation` migration seeds four development placeholder legal documents. It does not seed users.

## Tests

```powershell
dotnet test NovelVerseApi.slnx
```

Identity persistence and authenticated endpoint tests use Testcontainers with `postgres:16-alpine`; Docker must be running to execute those PostgreSQL-dependent assertions. The EF InMemory provider is not used.

## Out of scope and Sprint 1B

Stories, chapters, comments, advertisements, moderation, membership payments, media/R2, and real Google/Facebook OAuth are out of scope. Sprint 1B will validate actual Google and Facebook provider responses and feed verified provider identities into the existing Application flow; provider access tokens are not persisted by Sprint 1A.
