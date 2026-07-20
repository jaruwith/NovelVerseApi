# Pagination

Paginated endpoints use the query names `page` and `pageSize`.

- `page` defaults to 1 and must be at least 1.
- `pageSize` defaults to 20 and must be between 1 and 100.

Paginated responses contain `items`, `page`, `pageSize`, `totalItems`, `totalPages`, `hasPreviousPage`, and `hasNextPage`. Invalid pagination values produce a 400 validation Problem Details response.

The reusable, framework-independent request and response contracts are located in `NovelVerse.Application.Common.Pagination`.
