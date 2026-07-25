# NovelVerse API

Sprint 3A Story Type and Episode Core is implemented. See the [development guide](docs/development/SPRINT_03A_EPISODE_CORE.md) and [automated API smoke test](docs/testing/SPRINT_03A_API_SMOKE_TEST.md).

Sprint 3B Novel Content Blocks is implemented. See the [content-block guide](docs/development/SPRINT_03B_NOVEL_CONTENT_BLOCKS.md) and [automated Sprint 3B smoke test](docs/testing/SPRINT_03B_API_SMOKE_TEST.md).

## Delivery status

- Sprint 1A — Identity Foundation: complete
- Sprint 2 — Story Module: implemented (creator lifecycle, public discovery, categories, and reusable tags)

See [Sprint 2 Story Module](docs/development/SPRINT_02_STORY_MODULE.md) for endpoints, rules, examples, migrations, and tests.

NovelVerse API is the .NET backend foundation for the NovelVerse platform. The repository currently provides Clean Architecture project boundaries and shared HTTP API conventions; business features are not implemented yet.

## Technology stack

- .NET 10 and ASP.NET Core controllers
- Built-in ASP.NET Core OpenAPI generation and Problem Details
- Scalar OpenAPI UI in Development
- EF Core 10 with Npgsql and PostgreSQL 16
- JWT bearer authentication and hashed rotating refresh tokens
- xUnit and PostgreSQL Testcontainers integration tests

## Architecture

Requests flow from API controllers to Application service contracts and implementations, then to Infrastructure query or provider implementations where required. Domain remains framework-independent. Dependencies point inward: API references Application and Infrastructure; Infrastructure references Application and Domain; Application references Domain.

## Run locally

Build the solution:

```powershell
dotnet build NovelVerseApi.slnx
```

Run the Development HTTP profile:

```powershell
dotnet run --project NovelVerse.Api --launch-profile http
```

Local endpoints for that profile:

- OpenAPI JSON: `http://localhost:5039/openapi/v1.json`
- OpenAPI UI: `http://localhost:5039/scalar/v1`
- Health: `http://localhost:5039/api/v1/health`

Authenticated users can complete or update their creator profile with
`PUT /api/v1/users/me/profile`:

```json
{
  "displayName": "Novel Creator",
  "creatorSlug": "novel-creator"
}
```

The account must be ACTIVE. Creator slugs are globally unique lowercase
kebab-case values and may be changed only until the user's first story is
published. Display names remain editable afterward.

The root URL is intentionally unmapped and returns 404. OpenAPI JSON and Scalar UI are exposed only in Development.

## Current status

The shared API foundation and Sprint 1A Identity Foundation are implemented: social identity persistence, legal-document acceptance and activation, JWT access tokens, refresh rotation/revocation, and a Development-only simulated sign-in. The initial `IdentityFoundation` migration is included.

Real Google and Facebook OAuth are not implemented; they are planned for Sprint 1B. Password authentication is intentionally absent. See `docs/development/SPRINT_01A_IDENTITY_FOUNDATION.md` for PostgreSQL, User Secrets, migration, and test setup.
