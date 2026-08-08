using System.Data.Common;
using System.Runtime.InteropServices;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using NovelVerse.Infrastructure.Persistence;

return await MigrationCommand.RunAsync(args);

public static class MigrationCommand
{
    public const int ExpectedMigrationCount = 18;
    public const string ExpectedLastMigration = "20260804090851_NotificationsA1MarkAllPerformance";
    private const string AdvisoryLockExpression =
        "hashtextextended('novelverse-schema-migrations-v1', 0)";

    public static async Task<int> RunAsync(string[] args)
    {
        var verifyOnly = args.Length == 1 && string.Equals(args[0], "--verify-only", StringComparison.Ordinal);
        if (args.Length > 1 || (args.Length == 1 && !verifyOnly))
        {
            Console.Error.WriteLine("Usage: NovelVerse.Migrations [--verify-only]");
            return (int)MigrationExitCode.ConfigurationInvalid;
        }

        var connectionString = Environment.GetEnvironmentVariable("ConnectionStrings__NovelVerse");
        var expectedDatabase = Environment.GetEnvironmentVariable("NOVELVERSE_MIGRATION_EXPECTED_DATABASE");
        if (string.IsNullOrWhiteSpace(connectionString) || string.IsNullOrWhiteSpace(expectedDatabase))
        {
            Console.Error.WriteLine(
                "Migration configuration is incomplete. ConnectionStrings__NovelVerse and " +
                "NOVELVERSE_MIGRATION_EXPECTED_DATABASE are required.");
            return (int)MigrationExitCode.ConfigurationInvalid;
        }

        NpgsqlConnectionStringBuilder connection;
        try
        {
            connection = new NpgsqlConnectionStringBuilder(connectionString);
        }
        catch
        {
            Console.Error.WriteLine("Migration connection configuration is invalid.");
            return (int)MigrationExitCode.ConfigurationInvalid;
        }

        if (string.IsNullOrWhiteSpace(connection.Database) ||
            !string.Equals(connection.Database, expectedDatabase, StringComparison.Ordinal))
        {
            Console.Error.WriteLine("The configured database does not match the explicitly expected database.");
            return (int)MigrationExitCode.DatabaseMismatch;
        }

        var lockTimeoutSeconds = 60;
        var configuredLockTimeout = Environment.GetEnvironmentVariable(
            "NOVELVERSE_MIGRATION_LOCK_TIMEOUT_SECONDS");
        if (!string.IsNullOrWhiteSpace(configuredLockTimeout) &&
            (!int.TryParse(configuredLockTimeout, out lockTimeoutSeconds) ||
             lockTimeoutSeconds is < 1 or > 600))
        {
            Console.Error.WriteLine("NOVELVERSE_MIGRATION_LOCK_TIMEOUT_SECONDS must be between 1 and 600.");
            return (int)MigrationExitCode.ConfigurationInvalid;
        }

        using var cancellation = new CancellationTokenSource();
        ConsoleCancelEventHandler cancelHandler = (_, eventArgs) =>
        {
            eventArgs.Cancel = true;
            cancellation.Cancel();
        };
        Console.CancelKeyPress += cancelHandler;
        using var terminateHandler = OperatingSystem.IsWindows()
            ? null
            : PosixSignalRegistration.Create(PosixSignal.SIGTERM, signalContext =>
            {
                signalContext.Cancel = true;
                cancellation.Cancel();
            });

        var options = new DbContextOptionsBuilder<NovelVerseDbContext>()
            .UseNpgsql(connection.ConnectionString, postgres =>
                postgres.MigrationsAssembly(typeof(NovelVerseDbContext).Assembly.FullName))
            .Options;

        await using var db = new NovelVerseDbContext(options);
        db.Database.SetCommandTimeout(TimeSpan.FromMinutes(10));
        var lockHeld = false;
        try
        {
            var compiled = db.Database.GetMigrations().ToArray();
            if (compiled.Length != ExpectedMigrationCount ||
                !string.Equals(compiled[^1], ExpectedLastMigration, StringComparison.Ordinal))
            {
                Console.Error.WriteLine("The migration artifact inventory does not match its reviewed contract.");
                return (int)MigrationExitCode.ArtifactInventoryInvalid;
            }

            await db.Database.OpenConnectionAsync(cancellation.Token);
            var actualDatabase = await ScalarStringAsync(db.Database.GetDbConnection(),
                "SELECT current_database()", cancellation.Token);
            if (!string.Equals(actualDatabase, expectedDatabase, StringComparison.Ordinal))
            {
                Console.Error.WriteLine("The connected database does not match the explicitly expected database.");
                return (int)MigrationExitCode.DatabaseMismatch;
            }

            lockHeld = await AcquireLockAsync(
                db.Database.GetDbConnection(), TimeSpan.FromSeconds(lockTimeoutSeconds), cancellation.Token);
            if (!lockHeld)
            {
                Console.Error.WriteLine("Timed out waiting for the NovelVerse migration serialization lock.");
                return (int)MigrationExitCode.LockTimeout;
            }

            var applied = (await db.Database.GetAppliedMigrationsAsync(cancellation.Token)).ToArray();
            if (applied.Length > compiled.Length ||
                !applied.SequenceEqual(compiled.Take(applied.Length), StringComparer.Ordinal))
            {
                Console.Error.WriteLine("The database migration history is not a valid prefix of this artifact.");
                return (int)MigrationExitCode.IncompatibleHistory;
            }

            Console.WriteLine(
                $"Migration target verified: applied={applied.Length}, target={compiled.Length}, " +
                $"last={compiled[^1]}, mode={(verifyOnly ? "verify" : "apply")}.");

            if (!verifyOnly)
                await db.Database.MigrateAsync(cancellation.Token);

            var finalApplied = (await db.Database.GetAppliedMigrationsAsync(cancellation.Token)).ToArray();
            var pending = (await db.Database.GetPendingMigrationsAsync(cancellation.Token)).ToArray();
            if (!finalApplied.SequenceEqual(compiled, StringComparer.Ordinal) || pending.Length != 0)
            {
                Console.Error.WriteLine("Post-migration verification did not reach the compiled target.");
                return (int)MigrationExitCode.PostVerificationFailed;
            }

            Console.WriteLine(
                $"Migration {(verifyOnly ? "verification" : "application")} succeeded: " +
                $"applied={finalApplied.Length}, pending=0, last={compiled[^1]}.");
            return (int)MigrationExitCode.Success;
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            Console.Error.WriteLine("Migration execution was cancelled.");
            return (int)MigrationExitCode.Cancelled;
        }
        catch (NpgsqlException)
        {
            Console.Error.WriteLine("Migration database operation failed (NpgsqlException). No connection details were logged.");
            return (int)MigrationExitCode.DatabaseFailure;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine(
                $"Migration execution failed ({exception.GetType().Name}). No connection details were logged.");
            return (int)MigrationExitCode.MigrationFailure;
        }
        finally
        {
            Console.CancelKeyPress -= cancelHandler;
            if (lockHeld)
            {
                try
                {
                    await ExecuteScalarAsync(db.Database.GetDbConnection(),
                        $"SELECT pg_advisory_unlock({AdvisoryLockExpression})", CancellationToken.None);
                }
                catch
                {
                    Console.Error.WriteLine("Migration lock release was delegated to connection shutdown.");
                }
            }

            await db.Database.CloseConnectionAsync();
        }
    }

    private static async Task<bool> AcquireLockAsync(
        DbConnection connection,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        var deadline = DateTimeOffset.UtcNow.Add(timeout);
        while (DateTimeOffset.UtcNow < deadline)
        {
            var result = await ExecuteScalarAsync(connection,
                $"SELECT pg_try_advisory_lock({AdvisoryLockExpression})", cancellationToken);
            if (result is true)
                return true;
            await Task.Delay(TimeSpan.FromMilliseconds(250), cancellationToken);
        }
        return false;
    }

    private static async Task<object?> ExecuteScalarAsync(
        DbConnection connection,
        string commandText,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = commandText;
        command.CommandTimeout = 15;
        return await command.ExecuteScalarAsync(cancellationToken);
    }

    private static async Task<string?> ScalarStringAsync(
        DbConnection connection,
        string commandText,
        CancellationToken cancellationToken) =>
        (await ExecuteScalarAsync(connection, commandText, cancellationToken)) as string;
}

public enum MigrationExitCode
{
    Success = 0,
    MigrationFailure = 1,
    ConfigurationInvalid = 2,
    DatabaseFailure = 3,
    IncompatibleHistory = 4,
    LockTimeout = 5,
    DatabaseMismatch = 6,
    ArtifactInventoryInvalid = 7,
    PostVerificationFailed = 8,
    Cancelled = 130
}
