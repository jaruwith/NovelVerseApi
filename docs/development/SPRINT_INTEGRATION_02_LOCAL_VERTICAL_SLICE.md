# Integration Sprint 2 — Local End-to-End Vertical Slice

## Local architecture

- Next.js frontend: `http://localhost:3000`
- API HTTP profile: `http://localhost:5039`
- API HTTPS profile: `https://localhost:7005` plus `http://localhost:5039`
- PostgreSQL: `localhost:5432`, database and credentials supplied through the API connection string

The frontend uses `NEXT_PUBLIC_API_BASE_URL=http://localhost:5039`. No token, password, or signing key belongs in frontend environment files.

## CORS and middleware

The named `LocalFrontend` policy reads `Cors:AllowedOrigins`. Development configuration permits only `http://localhost:3000`, the methods used by the API, and `Authorization`, `Content-Type`, and `Accept`. It does not allow credentials or expose response headers.

Pipeline order is exception handler and development discovery endpoints, HTTPS redirection, CORS, authentication, authorization, then controllers. CORS therefore handles a valid preflight before bearer authentication. Production has no allowed origins by default and must receive an explicit deployment-specific allowlist.

## Authentication and onboarding

Development login is `POST /api/v1/dev/auth/social-sign-in` with provider, provider subject, email, and display name. It returns user plus access/refresh tokens. JWT validation retains issuer, audience, HMAC signing key, lifetime, and 30-second clock skew checks. Refreshing through `POST /api/v1/auth/refresh` rotates the refresh token and revokes the old record; invalid or reused tokens receive 401.

New accounts start as `PENDING_LEGAL_ACCEPTANCE`. Fetch `/api/v1/legal-documents/current`, explicitly accept current required Terms of Service and Privacy Notice through `/api/v1/legal-acceptances`, then complete `/api/v1/users/me/profile`. Creator operations require an `ACTIVE` user, display name, and creator slug. These guards are not bypassed.

## Startup and database

1. Start PostgreSQL and configure `ConnectionStrings:NovelVerse` using user secrets or environment configuration.
2. From `C:\work\NovelVerseApi`, apply existing migrations with `dotnet ef database update --project NovelVerse.Infrastructure --startup-project NovelVerse.Api`.
3. Start the HTTP profile: `dotnet run --project NovelVerse.Api --launch-profile http`.
4. Copy the frontend `.env.example` to `.env.local`.
5. From `C:\work\novelverse`, run `npm install` and `npm run dev`.
6. Open `http://localhost:3000/login`.

For HTTPS, trust the development certificate with `dotnet dev-certs https --trust`, select the API `https` profile, and set the frontend base URL to `https://localhost:7005`.

## Automated smoke test

With PostgreSQL and the Development API running:

```powershell
.\scripts\smoke-local-vertical-slice.ps1
```

The script creates uniquely named `example.test` development data, accepts required legal documents, completes a creator profile, creates a NOVEL and DRAFT episode, saves/reloads TEXT content, publishes both resources, and retrieves public episode content. Tokens remain in process memory and are not printed.

Automated API tests require Docker for PostgreSQL Testcontainers:

```powershell
dotnet test NovelVerse.Api.Tests\NovelVerse.Api.Tests.csproj
```

## Browser E2E

Run `npm run test:e2e:local` from `C:\work\novelverse`. The workflow verifies
Development login and onboarding, then exercises all three content types:
NOVEL text/image persistence and Preview, COMIC page upload/reorder/delete and
public reader, and VIDEO URL save/reload plus public iframe construction. It
uses real API persistence and rejects mock fallback.

Known limitations: production OAuth is absent, local storage is the current
development token persistence boundary, local image storage is for development,
and reader UI remains functional rather than polished. Production must configure
its own narrow CORS origins and must not reuse the Development login endpoint.
