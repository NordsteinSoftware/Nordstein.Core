using Autofac;
using Microsoft.EntityFrameworkCore;
using Nordstein.Core.Testing.Postgres;

namespace Nordstein.Core.Storage.Tests.Postgres;

/// <summary>
/// The one PostgreSQL server of this test process (docs/testing.md, "Container-backed tests": the
/// opt-in exception). It holds no test data: every test creates and drops a database of its own.
/// </summary>
internal static class SharedPostgres
{
    /// <summary>
    /// PostgreSQL 17, pinned by digest: the image the other PostgreSQL-backed tests of Core run
    /// on, so CI pulls one.
    /// </summary>
    public const string Image =
        "pgvector/pgvector:0.8.2-pg17@sha256:feb68f4f15446397d8cac7f4fe48fe4586de83160d1fc48b46283312d1a33966";

    /// <summary>
    /// CI sets this to 1, so a missing container runtime fails the suite instead of skipping it.
    /// </summary>
    public const string RequireVariable = "NORDSTEIN_CORE_REQUIRE_DOCKER_TESTS";

    private static readonly PostgresServer Server = new(new PostgresServerOptions
    {
        Image = Image,
        RequireVariable = RequireVariable,
    });

    // The tables of TestDbContext, created once from its model: it has no migrations, and a test
    // of a repository should not pay for creating seven tables.
    private static readonly PostgresTemplate TestTables = new("core_storage_tests", CreateTestTablesAsync);

    /// <summary>A database without any object, for the tests that migrate one.</summary>
    public static Task<PostgresDatabase> CreateEmptyDatabaseAsync(CancellationToken cancellationToken)
        => Server.CreateDatabaseAsync(cancellationToken);

    /// <summary>A database with the tables of <see cref="TestDbContext"/> and no row.</summary>
    public static Task<PostgresDatabase> CreateDatabaseAsync(CancellationToken cancellationToken)
        => Server.CreateDatabaseAsync(TestTables, cancellationToken);

    private static async Task CreateTestTablesAsync(string connectionString, CancellationToken cancellationToken)
    {
        var builder = new ContainerBuilder();
        builder.RegisterModule<Module>();
        builder.RegisterInstance(new DbContextOptionsBuilder<TestDbContext>().UseNpgsql(connectionString).Options);
        await using IContainer container = builder.Build();
        await container.Resolve<TestDbContext>().Database.EnsureCreatedAsync(cancellationToken);
    }
}
