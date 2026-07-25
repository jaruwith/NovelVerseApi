# Sprint 3B Automated API Smoke Test

`Sprint03BNovelContentSmokeTests` uses the real ASP.NET API and PostgreSQL 16 Testcontainers. No manual Project Owner endpoint testing is required.

It covers mixed ordered TEXT/IMAGE/DIVIDER content, replacement and obsolete-row removal, unique persisted SortOrder, null and invalid payloads, unsafe markup, COMIC/VIDEO rejection, ownership concealment, deleted Episodes, empty drafts, the NOVEL publish guard, stored word count, unpublished/public/unlisted/archived access, and OpenAPI discovery.

Domain tests directly cover block invariants, publication invariants, and deterministic Thai/mixed-language counting.

Run:

```powershell
dotnet test NovelVerseApi.slnx
```

Docker Desktop or another reachable Docker engine is required. Integration and smoke tests fail rather than skip if PostgreSQL Testcontainers cannot execute.
