# Sprint 3A Automated API Smoke Test

`Sprint03AEpisodeSmokeTests` starts PostgreSQL 16 through Testcontainers, applies all migrations, and drives the API through real HTTP. No Project Owner manual endpoint testing is required.

Coverage includes activation/profile requirements, Story type/mode responses, ownership concealment, Episode creation and Location, Thai slugs and collision suffixes, supplied slug and EpisodeNumber conflicts, StoryType locking, exact-set atomic reorder, lifecycle/delete, published slug immutability, public/unlisted behavior, Story publication gating, pagination, soft-delete persistence, and OpenAPI discovery.

`EpisodeMigrationTests` separately migrates to `StoryModule`, inserts an existing Story, applies `EpisodeCore`, and verifies `NOVEL` plus `VERTICAL` defaults.

Run `dotnet test NovelVerseApi.slnx`. Docker Desktop (or another reachable Docker engine) is required. Tests fail rather than skip when PostgreSQL Testcontainers cannot execute.
