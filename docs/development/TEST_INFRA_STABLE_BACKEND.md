# TEST-INFRA-001 Stable Backend Test Execution

The API test project is `NovelVerse.Api.Tests/NovelVerse.Api.Tests.csproj` and
must be invoked with its explicit path. The previous intermittent testhost
hangs were caused by parallel xUnit collection execution starting and disposing
multiple PostgreSQL/Testcontainers and WebApplicationFactory lifecycles at the
same time. This exhausted transient Docker/database resources and left testhost
processes during interrupted runs.

`NovelVerse.Api.Tests/AssemblyInfo.cs` now serializes test collections. Tests
remain asynchronous, but fixture startup and disposal are deterministic. A
normal run uses:

```powershell
dotnet test C:\work\NovelVerseApi\NovelVerse.Api.Tests\NovelVerse.Api.Tests.csproj -c Release --no-build --logger "console;verbosity=normal"
```

After completion, verify no `testhost.exe` whose executable path is under the
repository test output remains and that only the long-lived development
PostgreSQL container is running. If recovery is needed, stop only confirmed
orphaned testhost processes whose executable path is under
`NovelVerse.Api.Tests\bin`; never terminate unrelated `dotnet` processes.

Validation on 2026-07-28: two consecutive runs completed with 133/133 tests,
no skipped tests, no remaining testhost processes, and no disposable
PostgreSQL containers.
