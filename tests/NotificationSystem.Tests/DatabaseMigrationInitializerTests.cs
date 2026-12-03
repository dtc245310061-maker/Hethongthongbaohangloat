using Campaign.Api.Infrastructure;

namespace NotificationSystem.Tests;

public sealed class DatabaseMigrationInitializerTests
{
    private const string InitialMigrationId = "20261203135334_InitialCreate";
    private const string DeliveryAttemptMigrationId = "20261203135603_AddDeliveryAttemptHistory";
    private static readonly IReadOnlySet<string> KnownMigrations = new HashSet<string>
    {
        InitialMigrationId,
        DeliveryAttemptMigrationId
    };

    [Fact]
    public void DetermineAction_ForEmptyDatabase_AppliesMigrations()
    {
        var action = DatabaseMigrationInitializer.DetermineAction(
            new DatabaseSchemaSnapshot(false, false, false, false, false, new HashSet<string>()),
            KnownMigrations);

        Assert.Equal(MigrationInitializationAction.ApplyPendingMigrations, action);
    }

    [Fact]
    public void DetermineAction_ForCompatibleLegacyDatabase_AdoptsBaselineThenMigrates()
    {
        var action = DatabaseMigrationInitializer.DetermineAction(
            new DatabaseSchemaSnapshot(false, true, true, true, false, new HashSet<string>()),
            KnownMigrations);

        Assert.Equal(MigrationInitializationAction.AdoptLegacyBaseline, action);
    }

    [Fact]
    public void DetermineAction_WithExistingHistory_AppliesOnlyPendingMigrations()
    {
        var appliedMigrations = new HashSet<string> { InitialMigrationId };
        var action = DatabaseMigrationInitializer.DetermineAction(
            new DatabaseSchemaSnapshot(true, true, true, true, false, appliedMigrations),
            KnownMigrations);

        Assert.Equal(MigrationInitializationAction.ApplyPendingMigrations, action);
    }

    [Fact]
    public void DetermineAction_ForPartialLegacySchema_StopsWithoutApplyingMigrations()
    {
        var exception = Assert.Throws<InvalidOperationException>(() =>
            DatabaseMigrationInitializer.DetermineAction(
                new DatabaseSchemaSnapshot(false, true, true, false, false, new HashSet<string>()),
                KnownMigrations));

        Assert.Contains("incomplete legacy schema", exception.Message);
    }

    [Fact]
    public void DetermineAction_WhenHistoryRecordsAttemptMigrationButTableIsMissing_RejectsSchema()
    {
        var appliedMigrations = new HashSet<string>
        {
            InitialMigrationId,
            DeliveryAttemptMigrationId
        };
        var exception = Assert.Throws<InvalidOperationException>(() =>
            DatabaseMigrationInitializer.DetermineAction(
                new DatabaseSchemaSnapshot(true, true, true, true, false, appliedMigrations),
                KnownMigrations));

        Assert.Contains("does not match", exception.Message);
    }
}
