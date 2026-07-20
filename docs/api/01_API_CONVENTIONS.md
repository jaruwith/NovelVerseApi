# API conventions

NovelVerse HTTP endpoints use the `/api/v1` base route. Controllers are the HTTP boundary and delegate work to Application service interfaces; they do not contain business orchestration or call Infrastructure directly.

JSON property and dictionary keys use camel case. Date/time values are handled as UTC and serialized as ISO 8601 JSON values. Application service methods that perform asynchronous work accept a `CancellationToken`.

Successful endpoints return typed response models directly and use the HTTP status code appropriate to the outcome. They are not wrapped in a generic success or message envelope.

The root URL is intentionally unmapped and returns 404. API discovery is available from the Development-only OpenAPI UI.
