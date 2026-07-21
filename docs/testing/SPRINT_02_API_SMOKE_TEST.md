# Sprint 2 API Smoke Test

## Purpose

This document records the automated backend acceptance test for the Sprint 2 Story Module. The workflow runs through real HTTP endpoints hosted by `WebApplicationFactory` and a disposable PostgreSQL 16 database managed by Testcontainers.

The primary automated test is:

`NovelVerse.Api.Tests.Story.Sprint02ApiSmokeTests.CompleteSprint02WorkflowRunsThroughRealHttpAndPostgreSql`

No real access tokens, refresh tokens, passwords, signing keys, or other secrets are stored in this document or the test source.

## Workflow results

| Step | Workflow and expected result | Automated coverage | Result |
|---:|---|---|---|
| 1 | Development social sign-in creates a user and returns tokens. | Smoke test calls `POST /api/v1/dev/auth/social-sign-in` through HTTP. | PASS |
| 2 | A new user has `PENDING_LEGAL_ACCEPTANCE` status. | Smoke test asserts the sign-in user status. | PASS |
| 3 | Current required Terms of Service and Privacy Notice are returned. | Smoke test calls `GET /api/v1/legal-documents/current` and asserts both required document types. | PASS |
| 4 | Accepting all required documents changes the user to `ACTIVE`. | Smoke test posts both IDs to `POST /api/v1/legal-acceptances` and asserts `ACTIVE`. | PASS |
| 5 | `ActivatedAt` is populated. | Smoke test calls `GET /api/v1/users/me` after acceptance and asserts a timestamp. | PASS |
| 6 | An active user can update `DisplayName` and `CreatorSlug`. | Smoke test calls `PUT /api/v1/users/me/profile` and verifies the returned values. | PASS |
| 7 | Creator slug uniqueness is enforced. | A second active user attempts the same slug and receives HTTP 409. | PASS |
| 8 | A creator can create a `DRAFT` story. | Smoke test calls `POST /api/v1/creator/stories` and asserts `DRAFT`. | PASS |
| 9 | Story taxonomy responses contain no duplicate categories or tags. | Smoke test asserts unique response IDs; `StoryTaxonomyIntegrationTests` additionally verifies create, update, creator detail, and public detail. | PASS |
| 10 | A generated Thai story slug is usable. | Smoke test creates a Thai-titled story, checks the expected slug and validator, then reuses the slug during update and direct lookup. | PASS |
| 11 | Publishing requires a synopsis and active category. | Publishing the initially incomplete draft returns HTTP 400. | PASS |
| 12 | A valid draft can be published. | Smoke test adds synopsis/category/tags and successfully calls the publish endpoint. | PASS |
| 13 | `PublishedAt` is populated. | Publish response timestamp is asserted. | PASS |
| 14 | A published `UNLISTED` story is absent from the public list but available by direct URL. | Smoke test checks both `GET /api/v1/stories` and the creator-slug/story-slug route. | PASS |
| 15 | A published story cannot change slug. | Update with a different slug returns HTTP 409. | PASS |
| 16 | Archive changes status to `ARCHIVED` and sets `ArchivedAt`. | Archive response status and timestamp are asserted. | PASS |
| 17 | An archived story is unavailable through public detail. | Direct public request returns HTTP 404 after archive. | PASS |
| 18 | Restore changes the story to `DRAFT`. | Restore response status is asserted. | PASS |
| 19 | Restore clears `ArchivedAt` and `PublishedAt`. | Both response fields are asserted null. | PASS |
| 20 | A restored draft remains unavailable publicly. | Direct public request returns HTTP 404 after restore. | PASS |
| 21 | Another authenticated user cannot read or modify the private creator story. | Second user receives HTTP 404 from creator GET and PUT endpoints. | PASS |
| 22 | Delete is soft and excludes the story from ordinary creator/public queries. | Delete returns 204; subsequent creator detail, creator list, and public detail exclude the story. Existing database integration tests verify soft-delete persistence. | PASS |
| 23 | Refresh rotation and logout remain correct. | Original refresh token rotates and becomes unauthorized; logout revokes the replacement, which also becomes unauthorized. | PASS |
| 24 | Identity and API Foundation regressions remain passing. | The complete unfiltered `dotnet test NovelVerseApi.slnx` suite runs after the smoke test. | PASS |

## OpenAPI and Scalar results

| Check | Automated coverage | Result |
|---|---|---|
| OpenAPI declares an HTTP Bearer JWT scheme. | Smoke test parses `/openapi/v1.json` and verifies the `Bearer` scheme. | PASS |
| Authenticated operations declare the Bearer requirement. | Profile update and creator story operations are checked for operation security metadata. | PASS |
| Anonymous operations remain anonymous. | Development sign-in, refresh, and public story listing are checked for the absence of a security requirement. | PASS |
| All Story routes are present. | Smoke test asserts every creator lifecycle and public Story path in the OpenAPI document. | PASS |
| Profile completion route is present. | Smoke test asserts `PUT /api/v1/users/me/profile`. | PASS |
| Scalar persists the selected Bearer authentication. | Smoke test loads `/scalar/v1` and verifies the emitted `persistAuth` configuration and preferred `Bearer` scheme. | PASS |
| Scalar sends `Authorization: Bearer <token>`. | The OpenAPI HTTP bearer scheme plus Scalar preferred/persistent authentication configuration drives Scalar's generated authenticated requests. | PASS |

## Persistence checks

The tests query PostgreSQL directly where an HTTP response alone is insufficient. They verify that `story_categories` and `story_tags` contain exactly the expected number of composite-key rows. Tag reuse and taxonomy replacement are covered by `StoryTaxonomyIntegrationTests`.

Each test run uses a fresh Testcontainers PostgreSQL database and disposes it afterward. No development or production data requires cleanup.

## Known limitations

- Development social sign-in is a test-only identity path, not Google or Facebook OAuth.
- This validates backend behavior and generated Scalar configuration; browser rendering and frontend user experience belong to frontend acceptance testing.
- Performance/load, email, media, chapters, moderation, and search are outside the Sprint 2 Story Module scope.

## Acceptance conclusion

The automated backend workflow is the Sprint 2 API acceptance gate. Product Owner manual API testing is not required and is deferred to frontend acceptance testing of user-visible workflows.
