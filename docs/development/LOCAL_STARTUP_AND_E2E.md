# Local Startup and Browser E2E

## Supported mode

Use the Release build with the Development environment and the explicit local configuration. From `NovelVerseApi`:

```powershell
dotnet restore
dotnet build NovelVerseApi.slnx -c Release
dotnet user-secrets set "ConnectionStrings:NovelVerse" "<local PostgreSQL connection>" --project NovelVerse.Api/NovelVerse.Api.csproj
dotnet user-secrets set "Jwt:SigningKey" "<local development key>" --project NovelVerse.Api/NovelVerse.Api.csproj
.\scripts\start-local-api.ps1
```

The script requires `ConnectionStrings__NovelVerse` and `Jwt__SigningKey` to be available through User Secrets or the current process environment. It never prints values. It uses `http://localhost:5039` and waits for repeated HTTP 200 health responses before returning. Stop it with `.\scripts\start-local-api.ps1 -Action stop`.

The frontend runs at `http://localhost:3000`; Browser E2E must start the API using this contract and must not launch the executable without configuration. The existing smoke workflow remains the API contract check.

## Direct executable mode

Direct executable launch is validation-only. It must receive `ASPNETCORE_ENVIRONMENT=Development`, `DOTNET_ENVIRONMENT=Development`, `ASPNETCORE_URLS=http://localhost:5039`, `ConnectionStrings__NovelVerse`, and `Jwt__SigningKey` explicitly. User Secrets are a development-host feature and are not implicitly loaded by a published executable.

## Data Protection and logging

Development Data Protection keys are local machine state under the ASP.NET user key directory and are never tracked. If that directory is unreadable, stop the API, back it up before replacement, repair permissions, and allow a fresh ring to be generated. Clearing or replacing keys invalidates only local development cookies. Production must use its managed persistent key store.

Development Event Log output is disabled so a noninteractive process cannot crash when Windows Event Log is unavailable; console/file logs remain available. Do not log JWTs, cookies, connection strings, or secrets.

## HTTPS

Development explicitly serves HTTP localhost for Browser E2E and does not redirect to an unavailable HTTPS endpoint. Non-Development environments retain HTTPS redirection. Cookie Secure/SameSite behavior remains environment-specific: local HTTP permits the Development cookie mode; production requires Secure cookies and the deployed API/frontend topology.

## Troubleshooting

Check port ownership with `Get-NetTCPConnection -State Listen -LocalPort 5039`. The script stops only an executable whose path matches `NovelVerse.Api.exe`; it never terminates unrelated `dotnet.exe` processes. On failure, inspect the bounded local logs in `%TEMP%\novelverse-api`. Managed exceptions and inner exceptions there are more useful than Windows error `0xe0434352`.
