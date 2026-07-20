# Authentication convention

Protected NovelVerse endpoints will use the standard HTTP header form:

```http
Authorization: Bearer <JWT>
```

JWT authentication and Identity are not implemented. No endpoint currently issues, parses, or validates tokens. A request that lacks valid authentication on a future protected endpoint will use 401 Problem Details; an authenticated caller without permission will use 403 Problem Details.

Tokens and authorization header values must never be logged or included in error responses.
