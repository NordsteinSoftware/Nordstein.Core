using Autofac;
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Nordstein.Core.Domain.Exceptions;
using Nordstein.Core.Testing;
using Nordstein.Core.Testing.Postgres;
using Npgsql;

namespace Nordstein.Core.Storage.Tests.Postgres;

/// <summary>
/// <see cref="IStorageDatabase"/> and the unique violation of a save on a real PostgreSQL, with a
/// context that has a migration (ADR 0012). Each container stands for one node of a product.
/// </summary>
[TestClass]
[TestCategory("Integration")]
public sealed class PostgresStorageDatabaseTests : BaseTest<Module>
{
    [TestMethod]
    public async Task MigrateAsync_OnAnEmptyDatabase_AppliesTheMigrations()
    {
        await using PostgresDatabase database = await SharedPostgres.CreateEmptyDatabaseAsync(CancellationToken);
        using IContainer node = NodeOn(database.ConnectionString);

        await node.Resolve<IStorageDatabase>().MigrateAsync(CancellationToken);

        (await ScalarAsync<long>(database, "SELECT count(*) FROM \"__EFMigrationsHistory\"")).Should().Be(1);
        (await ScalarAsync<long>(
            database,
            "SELECT count(*) FROM information_schema.tables WHERE table_schema = 'notes' AND table_name = 'Notes'"))
            .Should().Be(1);
    }

    [TestMethod]
    public async Task MigrateAsync_CalledAgain_AppliesNothing()
    {
        await using PostgresDatabase database = await SharedPostgres.CreateEmptyDatabaseAsync(CancellationToken);
        using IContainer node = NodeOn(database.ConnectionString);
        var storage = node.Resolve<IStorageDatabase>();
        await storage.MigrateAsync(CancellationToken);
        await AddNoteAsync(node, 1, "kept across a second start");

        await storage.MigrateAsync(CancellationToken);

        (await ScalarAsync<long>(database, "SELECT count(*) FROM \"__EFMigrationsHistory\"")).Should().Be(1);
        (await ScalarAsync<long>(database, "SELECT count(*) FROM notes.\"Notes\"")).Should().Be(1);
    }

    [TestMethod]
    public async Task MigrateAsync_FromEightNodesAtOnce_AppliesEachMigrationOnce()
    {
        // Every node of a product migrates when it starts. The provider holds a lock on the
        // database while one of them does; the others wait and find nothing left.
        await using PostgresDatabase database = await SharedPostgres.CreateEmptyDatabaseAsync(CancellationToken);
        IContainer[] nodes = [.. Enumerable.Range(0, 8).Select(_ => NodeOn(database.ConnectionString))];
        try
        {
            using var start = new SemaphoreSlim(0);
            Task[] migrations = [.. nodes.Select(node => Task.Run(
                async () =>
                {
                    await start.WaitAsync(CancellationToken);
                    await node.Resolve<IStorageDatabase>().MigrateAsync(CancellationToken);
                },
                CancellationToken))];

            start.Release(nodes.Length);
            await Task.WhenAll(migrations);
        }
        finally
        {
            foreach (IContainer node in nodes)
            {
                await node.DisposeAsync();
            }
        }

        (await ScalarAsync<long>(database, "SELECT count(*) FROM \"__EFMigrationsHistory\"")).Should().Be(1);
    }

    [TestMethod]
    public async Task MigrateAsync_WhenTheDatabaseDoesNotExist_CreatesIt()
    {
        await using PostgresDatabase database = await SharedPostgres.CreateEmptyDatabaseAsync(CancellationToken);
        string missing = database.Name + "_missing";
        using IContainer node = NodeOn(ConnectionStringOf(database, missing));
        try
        {
            await node.Resolve<IStorageDatabase>().MigrateAsync(CancellationToken);

            (await ScalarAsync<long>(database, $"SELECT count(*) FROM pg_database WHERE datname = '{missing}'"))
                .Should().Be(1);
            (await node.Resolve<IStorageDatabase>().CanConnectAsync(CancellationToken)).Should().BeTrue();
        }
        finally
        {
            // The harness drops the database it created, not the one this test made beside it.
            NpgsqlConnection.ClearAllPools();
            await ExecuteAsync(database, $"DROP DATABASE IF EXISTS \"{missing}\" WITH (FORCE)");
        }
    }

    [TestMethod]
    public async Task MigrateAsync_Cancelled_ThrowsAndAppliesNothing()
    {
        await using PostgresDatabase database = await SharedPostgres.CreateEmptyDatabaseAsync(CancellationToken);
        using IContainer node = NodeOn(database.ConnectionString);
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();

        Func<Task> act = () => node.Resolve<IStorageDatabase>().MigrateAsync(cancelled.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
        (await ScalarAsync<long>(
            database,
            "SELECT count(*) FROM information_schema.tables WHERE table_schema = 'notes'")).Should().Be(0);
    }

    [TestMethod]
    public async Task CanConnectAsync_OnADatabaseThatAnswers_ReturnsTrue()
    {
        await using PostgresDatabase database = await SharedPostgres.CreateEmptyDatabaseAsync(CancellationToken);
        using IContainer node = NodeOn(database.ConnectionString);

        (await node.Resolve<IStorageDatabase>().CanConnectAsync(CancellationToken)).Should().BeTrue();
    }

    [TestMethod]
    public async Task CanConnectAsync_WhenTheDatabaseDoesNotExist_ReturnsFalse()
    {
        await using PostgresDatabase database = await SharedPostgres.CreateEmptyDatabaseAsync(CancellationToken);
        using IContainer node = NodeOn(ConnectionStringOf(database, database.Name + "_absent"));

        (await node.Resolve<IStorageDatabase>().CanConnectAsync(CancellationToken)).Should().BeFalse();
    }

    [TestMethod]
    public async Task SaveChangesAsync_ValueOfAUniqueIndexTakenByAnotherRow_ThrowsEntityAlreadyExists()
    {
        await using PostgresDatabase database = await SharedPostgres.CreateEmptyDatabaseAsync(CancellationToken);
        using IContainer node = NodeOn(database.ConnectionString);
        await node.Resolve<IStorageDatabase>().MigrateAsync(CancellationToken);
        await AddNoteAsync(node, 1, "taken");

        Func<Task> act = () => AddNoteAsync(node, 2, "taken");

        (await act.Should().ThrowAsync<EntityAlreadyExistsException>())
            .WithMessage("*'NoteRow'*")
            .WithInnerException<DbUpdateException>()
            .WithInnerException<PostgresException>()
            .Which.SqlState.Should().Be(PostgresErrorCodes.UniqueViolation);
        (await ScalarAsync<long>(database, "SELECT count(*) FROM notes.\"Notes\"")).Should().Be(1);
    }

    [TestMethod]
    public async Task SaveChangesAsync_RefusedForAnotherReason_PassesTheProvidersExceptionOn()
    {
        // A text a check constraint refuses is no unique violation: SQLSTATE 23514.
        await using PostgresDatabase database = await SharedPostgres.CreateEmptyDatabaseAsync(CancellationToken);
        using IContainer node = NodeOn(database.ConnectionString);
        await node.Resolve<IStorageDatabase>().MigrateAsync(CancellationToken);
        await ExecuteAsync(database, "ALTER TABLE notes.\"Notes\" ADD CONSTRAINT short_text CHECK (length(\"Text\") < 5)");

        Func<Task> act = () => AddNoteAsync(node, 1, "longer than the check allows");

        (await act.Should().ThrowExactlyAsync<DbUpdateException>())
            .WithInnerException<PostgresException>()
            .Which.SqlState.Should().Be(PostgresErrorCodes.CheckViolation);
    }

    private async Task AddNoteAsync(IContainer node, int id, string text)
    {
        using ILifetimeScope work = node.BeginLifetimeScope();
        MigratedDbContext context = work.Resolve<MigratedDbContext>();
        context.Add(new NoteRow { Id = id, Text = text });
        await context.SaveChangesAsync(CancellationToken);
    }

    /// <summary>One node of a product on the database: the foundation, the model and the provider.</summary>
    private static IContainer NodeOn(string connectionString)
    {
        var builder = new ContainerBuilder();
        builder.RegisterModule(new StorageFoundationModule<MigratedDbContext>());
        builder.RegisterType<NoteRowModel>().As<IModelConfiguration>();
        builder.RegisterInstance(new DbContextOptionsBuilder<MigratedDbContext>().UseNpgsql(connectionString).Options);
        return builder.Build();
    }

    private static string ConnectionStringOf(PostgresDatabase database, string otherDatabase)
        => new NpgsqlConnectionStringBuilder(database.ConnectionString) { Database = otherDatabase }.ConnectionString;

    private async Task<TValue> ScalarAsync<TValue>(PostgresDatabase database, string sql)
    {
        await using var connection = new NpgsqlConnection(database.ConnectionString);
        await connection.OpenAsync(CancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        object? value = await command.ExecuteScalarAsync(CancellationToken);
        return value is TValue typed
            ? typed
            : throw new InvalidOperationException($"'{sql}' answered {value ?? "null"}, not a {typeof(TValue).Name}.");
    }

    private async Task ExecuteAsync(PostgresDatabase database, string sql)
    {
        await using var connection = new NpgsqlConnection(database.ConnectionString);
        await connection.OpenAsync(CancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync(CancellationToken);
    }
}
