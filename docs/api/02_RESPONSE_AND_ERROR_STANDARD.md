# Response and error standard

Errors use `application/problem+json` Problem Details. Error responses include:

- `status`: HTTP status code.
- `title`: short, safe summary.
- `detail`: safe client-facing explanation.
- `instance`: request path.
- `errorCode`: stable machine-readable code.
- `traceId`: request correlation identifier.
- `errors`: field-level validation messages when applicable.

Current exception mappings are:

| Condition | Status | `errorCode` |
| --- | ---: | --- |
| Validation/input error | 400 | `validation_error` |
| Authentication required | 401 | `unauthorized` |
| Access forbidden | 403 | `forbidden` |
| Resource not found | 404 | `not_found` |
| Business-state conflict | 409 | `conflict` |
| Unexpected failure | 500 | `internal_server_error` |

Unexpected exceptions are logged with request method and path. The response never includes stack traces, exception internals, request bodies, tokens, secrets, or sensitive values.
