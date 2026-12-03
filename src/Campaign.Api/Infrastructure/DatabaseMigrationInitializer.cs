using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Notification.Persistence;

namespace Campaign.Api.Infrastructure;

internal static class DatabaseMigrationInitializer
{
    private const string InitialMigrationId = "20261203135334_InitialCreate";
    private const string DeliveryAttemptMigrationId = "20261203135603_AddDeliveryAttemptHistory";
    private const string EfProductVersion = "10.0.4";

    private static readonly ExpectedColumn[] CoreColumns =
    [
        new("Campaigns", "Id", "uuid", null, false),
        new("Campaigns", "Name", "character varying", 200, false),
        new("Campaigns", "Subject", "character varying", 300, false),
        new("Campaigns", "Body", "text", null, false),
        new("Campaigns", "Status", "character varying", 32, false),
        new("Campaigns", "CreatedAtUtc", "timestamp with time zone", null, false),
        new("Campaigns", "StartedAtUtc", "timestamp with time zone", null, true),
        new("Campaigns", "CompletedAtUtc", "timestamp with time zone", null, true),
        new("Deliveries", "Id", "uuid", null, false),
        new("Deliveries", "CampaignId", "uuid", null, false),
        new("Deliveries", "RecipientEmail", "character varying", 320, false),
        new("Deliveries", "RecipientName", "character varying", 200, true),
        new("Deliveries", "Status", "character varying", 32, false),
        new("Deliveries", "AttemptCount", "integer", null, false),
        new("Deliveries", "LastError", "character varying", 2000, true),
        new("Deliveries", "CreatedAtUtc", "timestamp with time zone", null, false),
        new("Deliveries", "UpdatedAtUtc", "timestamp with time zone", null, false),
        new("Deliveries", "SentAtUtc", "timestamp with time zone", null, true),
        new("OutboxMessages", "Id", "uuid", null, false),
        new("OutboxMessages", "DeliveryId", "uuid", null, false),
        new("OutboxMessages", "CampaignId", "uuid", null, false),
        new("OutboxMessages", "CreatedAtUtc", "timestamp with time zone", null, false),
        new("OutboxMessages", "PublishedAtUtc", "timestamp with time zone", null, true),
        new("OutboxMessages", "PublishAttemptCount", "integer", null, false)
    ];

    private static readonly ExpectedColumn[] DeliveryAttemptColumns =
    [
        new("DeliveryAttempts", "Id", "uuid", null, false),
        new("DeliveryAttempts", "DeliveryId", "uuid", null, false),
        new("DeliveryAttempts", "AttemptNumber", "integer", null, false),
        new("DeliveryAttempts", "Status", "character varying", 32, false),
        new("DeliveryAttempts", "Error", "character varying", 2000, true),
        new("DeliveryAttempts", "StartedAtUtc", "timestamp with time zone", null, false),
        new("DeliveryAttempts", "CompletedAtUtc", "timestamp with time zone", null, true)
    ];

    private static readonly string[] CoreConstraints =
    [
        "PK_Campaigns",
        "PK_Deliveries",
        "FK_Deliveries_Campaigns_CampaignId",
        "PK_OutboxMessages",
        "FK_OutboxMessages_Deliveries_DeliveryId"
    ];

    private static readonly string[] CoreIndexes =
    [
        "IX_Campaigns_CreatedAtUtc",
        "IX_Deliveries_CampaignId_Status",
        "IX_Deliveries_UpdatedAtUtc",
        "IX_OutboxMessages_DeliveryId",
        "IX_OutboxMessages_PublishedAtUtc_CreatedAtUtc"
    ];

    public static async Task InitializeAsync(
        NotificationDbContext database,
        CancellationToken cancellationToken)
    {
        if (!database.Database.IsRelational())
        {
            return;
        }

        var connection = database.Database.GetDbConnection();
        await database.Database.OpenConnectionAsync(cancellationToken);
        try
        {
            var schema = await ReadSchemaSnapshotAsync(connection, cancellationToken);
            var knownMigrations = database.Database.GetMigrations()
                .ToHashSet(StringComparer.Ordinal);
            var action = DetermineAction(schema, knownMigrations);

            var schemaIsAlreadyInitialized =
                action == MigrationInitializationAction.AdoptLegacyBaseline
                || schema.AppliedMigrations.Contains(InitialMigrationId, StringComparer.Ordinal);
            if (schemaIsAlreadyInitialized)
            {
                var includeAttempts = schema.AppliedMigrations.Contains(DeliveryAttemptMigrationId);
                var problems = await FindSchemaProblemsAsync(
                    connection,
                    includeAttempts,
                    schema.HistoryTableExists,
                    cancellationToken);
                if (problems.Count > 0)
                {
                    throw new InvalidOperationException(
                        $"The PostgreSQL schema is incompatible with the known migrations: {string.Join("; ", problems)}. No migrations were applied.");
                }
            }

            if (action == MigrationInitializationAction.AdoptLegacyBaseline)
            {
                await RecordBaselineAsync(connection, schema.HistoryTableExists, cancellationToken);
            }
        }
        finally
        {
            await database.Database.CloseConnectionAsync();
        }

        await database.Database.MigrateAsync(cancellationToken);
    }

    internal static MigrationInitializationAction DetermineAction(
        DatabaseSchemaSnapshot schema,
        IReadOnlySet<string> knownMigrations)
    {
        var unknownMigrations = schema.AppliedMigrations.Except(knownMigrations, StringComparer.Ordinal).ToList();
        if (unknownMigrations.Count > 0)
        {
            throw new InvalidOperationException(
                $"The database records unknown migrations: {string.Join(", ", unknownMigrations)}.");
        }

        if (!schema.HistoryTableExists && schema.AppliedMigrations.Count > 0)
        {
            throw new InvalidOperationException("Migration history was returned although its table is absent.");
        }

        var coreTableCount = (schema.CampaignsTableExists ? 1 : 0)
            + (schema.DeliveriesTableExists ? 1 : 0)
            + (schema.OutboxTableExists ? 1 : 0);
        var coreSchemaComplete = coreTableCount == 3;
        var hasAnyApplicationTable = coreTableCount > 0 || schema.DeliveryAttemptsTableExists;
        var baselineApplied = schema.AppliedMigrations.Contains(InitialMigrationId, StringComparer.Ordinal);
        var attemptMigrationApplied = schema.AppliedMigrations.Contains(DeliveryAttemptMigrationId, StringComparer.Ordinal);

        if (coreTableCount is > 0 and < 3)
        {
            throw new InvalidOperationException(
                "The database contains an incomplete legacy schema. No migrations were applied; inspect the tables before retrying.");
        }

        if (baselineApplied)
        {
            if (!coreSchemaComplete || attemptMigrationApplied != schema.DeliveryAttemptsTableExists)
            {
                throw new InvalidOperationException(
                    "The database migration history does not match the existing application tables. No migrations were applied.");
            }

            return MigrationInitializationAction.ApplyPendingMigrations;
        }

        if (schema.AppliedMigrations.Count > 0)
        {
            throw new InvalidOperationException(
                "The database has migration records but no recognized baseline migration. No migrations were applied.");
        }

        if (!hasAnyApplicationTable)
        {
            return MigrationInitializationAction.ApplyPendingMigrations;
        }

        if (coreSchemaComplete && !schema.DeliveryAttemptsTableExists)
        {
            return MigrationInitializationAction.AdoptLegacyBaseline;
        }

        throw new InvalidOperationException(
            "The database contains application tables that do not match a supported legacy or migrated schema. No migrations were applied.");
    }

    private static async Task<DatabaseSchemaSnapshot> ReadSchemaSnapshotAsync(
        DbConnection connection,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT
                to_regclass('public."__EFMigrationsHistory"') IS NOT NULL,
                to_regclass('public."Campaigns"') IS NOT NULL,
                to_regclass('public."Deliveries"') IS NOT NULL,
                to_regclass('public."OutboxMessages"') IS NOT NULL,
                to_regclass('public."DeliveryAttempts"') IS NOT NULL
            """;

        bool historyTableExists;
        bool campaignsTableExists;
        bool deliveriesTableExists;
        bool outboxTableExists;
        bool deliveryAttemptsTableExists;
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            if (!await reader.ReadAsync(cancellationToken))
            {
                throw new InvalidOperationException("PostgreSQL did not return the database schema state.");
            }

            historyTableExists = reader.GetBoolean(0);
            campaignsTableExists = reader.GetBoolean(1);
            deliveriesTableExists = reader.GetBoolean(2);
            outboxTableExists = reader.GetBoolean(3);
            deliveryAttemptsTableExists = reader.GetBoolean(4);
        }

        IReadOnlySet<string> appliedMigrations = new HashSet<string>(StringComparer.Ordinal);
        if (historyTableExists)
        {
            var historyProblems = await FindColumnProblemsAsync(
                connection,
                [new("__EFMigrationsHistory", "MigrationId", "character varying", 150, false),
                 new("__EFMigrationsHistory", "ProductVersion", "character varying", 32, false)],
                cancellationToken);
            if (historyProblems.Count > 0)
            {
                throw new InvalidOperationException(
                    $"The PostgreSQL migration history table is incompatible: {string.Join("; ", historyProblems)}.");
            }

            appliedMigrations = (await GetAppliedMigrationsAsync(connection, cancellationToken))
                .ToHashSet(StringComparer.Ordinal);
        }

        return new DatabaseSchemaSnapshot(
            historyTableExists,
            campaignsTableExists,
            deliveriesTableExists,
            outboxTableExists,
            deliveryAttemptsTableExists,
            appliedMigrations);
    }

    private static async Task<IReadOnlyList<string>> FindSchemaProblemsAsync(
        DbConnection connection,
        bool includeAttempts,
        bool includeMigrationHistory,
        CancellationToken cancellationToken)
    {
        var expectedColumns = CoreColumns
            .Concat(includeAttempts ? DeliveryAttemptColumns : [])
            .ToArray();
        var problems = await FindColumnProblemsAsync(connection, expectedColumns, cancellationToken);

        var expectedConstraints = includeAttempts
            ? CoreConstraints.Concat(["PK_DeliveryAttempts", "FK_DeliveryAttempts_Deliveries_DeliveryId"]).ToArray()
            : CoreConstraints;
        var existingConstraints = await ReadNamesAsync(
            connection,
            """
            SELECT conname
            FROM pg_constraint
            WHERE connamespace = 'public'::regnamespace
            """,
            cancellationToken);
        problems.AddRange(expectedConstraints
            .Except(existingConstraints, StringComparer.Ordinal)
            .Select(name => $"constraint {name} is missing"));

        var expectedIndexes = includeAttempts
            ? CoreIndexes.Concat(["IX_DeliveryAttempts_DeliveryId_AttemptNumber"]).ToArray()
            : CoreIndexes;
        var existingIndexes = await ReadNamesAsync(
            connection,
            "SELECT indexname FROM pg_indexes WHERE schemaname = 'public'",
            cancellationToken);
        problems.AddRange(expectedIndexes
            .Except(existingIndexes, StringComparer.Ordinal)
            .Select(name => $"index {name} is missing"));

        if (includeMigrationHistory)
        {
            var historyProblems = await FindColumnProblemsAsync(
                connection,
                [new("__EFMigrationsHistory", "MigrationId", "character varying", 150, false),
                 new("__EFMigrationsHistory", "ProductVersion", "character varying", 32, false)],
                cancellationToken);
            problems.AddRange(historyProblems);
        }

        return problems;
    }

    private static async Task<List<string>> FindColumnProblemsAsync(
        DbConnection connection,
        IReadOnlyList<ExpectedColumn> expectedColumns,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT table_name, column_name, data_type, character_maximum_length, is_nullable
            FROM information_schema.columns
            WHERE table_schema = 'public'
            """;

        var actualColumns = new Dictionary<string, ActualColumn>(StringComparer.Ordinal);
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                var key = $"{reader.GetString(0)}.{reader.GetString(1)}";
                int? length = reader.IsDBNull(3) ? null : Convert.ToInt32(reader.GetValue(3));
                actualColumns[key] = new ActualColumn(reader.GetString(2), length, reader.GetString(4) == "YES");
            }
        }

        var problems = new List<string>();
        foreach (var expected in expectedColumns)
        {
            var key = $"{expected.Table}.{expected.Name}";
            if (!actualColumns.TryGetValue(key, out var actual))
            {
                problems.Add($"column {key} is missing");
                continue;
            }

            if (actual.DataType != expected.DataType
                || actual.MaximumLength != expected.MaximumLength
                || actual.Nullable != expected.Nullable)
            {
                problems.Add(
                    $"column {key} has type {actual.DataType}({actual.MaximumLength}) nullable={actual.Nullable}, expected {expected.DataType}({expected.MaximumLength}) nullable={expected.Nullable}");
            }
        }

        return problems;
    }

    private static async Task<HashSet<string>> ReadNamesAsync(
        DbConnection connection,
        string query,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = query;
        var names = new HashSet<string>(StringComparer.Ordinal);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            names.Add(reader.GetString(0));
        }

        return names;
    }

    private static async Task<IReadOnlyList<string>> GetAppliedMigrationsAsync(
        DbConnection connection,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT "MigrationId"
            FROM public."__EFMigrationsHistory"
            ORDER BY "MigrationId"
            """;
        var migrations = new List<string>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            migrations.Add(reader.GetString(0));
        }

        return migrations;
    }

    private static async Task RecordBaselineAsync(
        DbConnection connection,
        bool historyTableExists,
        CancellationToken cancellationToken)
    {
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        if (!historyTableExists)
        {
            await using var createCommand = connection.CreateCommand();
            createCommand.Transaction = transaction;
            createCommand.CommandText = """
                CREATE TABLE IF NOT EXISTS "__EFMigrationsHistory" (
                    "MigrationId" character varying(150) NOT NULL,
                    "ProductVersion" character varying(32) NOT NULL,
                    CONSTRAINT "PK___EFMigrationsHistory" PRIMARY KEY ("MigrationId")
                )
                """;
            await createCommand.ExecuteNonQueryAsync(cancellationToken);
        }

        await using var insertCommand = connection.CreateCommand();
        insertCommand.Transaction = transaction;
        insertCommand.CommandText = """
            INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
            VALUES (@migrationId, @productVersion)
            ON CONFLICT ("MigrationId") DO NOTHING
            """;
        AddParameter(insertCommand, "migrationId", InitialMigrationId);
        AddParameter(insertCommand, "productVersion", EfProductVersion);
        await insertCommand.ExecuteNonQueryAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    private static void AddParameter(DbCommand command, string name, string value)
    {
        var parameter = command.CreateParameter();
        parameter.ParameterName = name;
        parameter.Value = value;
        command.Parameters.Add(parameter);
    }

    private sealed record ExpectedColumn(
        string Table,
        string Name,
        string DataType,
        int? MaximumLength,
        bool Nullable);

    private sealed record ActualColumn(string DataType, int? MaximumLength, bool Nullable);
}

internal enum MigrationInitializationAction
{
    ApplyPendingMigrations,
    AdoptLegacyBaseline
}

internal sealed record DatabaseSchemaSnapshot(
    bool HistoryTableExists,
    bool CampaignsTableExists,
    bool DeliveriesTableExists,
    bool OutboxTableExists,
    bool DeliveryAttemptsTableExists,
    IReadOnlySet<string> AppliedMigrations);
