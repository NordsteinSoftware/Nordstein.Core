using Autofac;
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Nordstein.Core.Common.Tenancy;
using Nordstein.Core.Domain;
using Nordstein.Core.Domain.Exceptions;
using Nordstein.Core.Storage.Postgres.Tests.Internal;
using Nordstein.Core.Testing;
using Nordstein.Core.Testing.Logging;
using Nordstein.Core.Testing.Postgres;
using Npgsql;

namespace Nordstein.Core.Storage.Postgres.Tests;

/// <summary>
/// <see cref="PostgresStorageModule{TContext}"/> on a real PostgreSQL: the context a product gets
/// from it migrates, writes and reads, each tenant on its own database, and a pool gives its
/// connections back when its scope ends (ADR 0012).
/// </summary>
[TestClass]
[TestCategory("Integration")]
public sealed class PostgresStorageModuleDatabaseTests : BaseTest<Module>
{
    [TestMethod]
    public async Task Context_OfTheModule_MigratesWritesAndReads()
    {
        await using PostgresDatabase database = await SharedPostgres.CreateDatabaseAsync(CancellationToken);
        using IContainer product = Build(Options(database));

        await product.Resolve<IStorageDatabase>().MigrateAsync(CancellationToken);
        await AddNoteAsync(product, 1, "written through the module");

        (await TextsAsync(product)).Should().Equal("written through the module");
        (await product.Resolve<IStorageDatabase>().CanConnectAsync(CancellationToken)).Should().BeTrue();
    }

    [TestMethod]
    public async Task Tenants_EachWithADatabaseOfItsOwn_MigrateAndWriteApart()
    {
        await using PostgresDatabase ofTheNorth = await SharedPostgres.CreateDatabaseAsync(CancellationToken);
        await using PostgresDatabase ofTheSouth = await SharedPostgres.CreateDatabaseAsync(CancellationToken);
        using IContainer product = Build();
        await using ILifetimeScope north = product.BeginTenantScope(Options(ofTheNorth));
        await using ILifetimeScope south = product.BeginTenantScope(Options(ofTheSouth));

        await north.Resolve<IStorageDatabase>().MigrateAsync(CancellationToken);
        await south.Resolve<IStorageDatabase>().MigrateAsync(CancellationToken);
        await AddNoteAsync(north, 1, "of the north");
        await AddNoteAsync(south, 1, "of the south");

        (await TextsAsync(north)).Should().Equal("of the north");
        (await TextsAsync(south)).Should().Equal("of the south");
    }

    [TestMethod]
    public async Task Pool_WhenItsTenantScopeEnds_ClosesItsConnections()
    {
        await using PostgresDatabase database = await SharedPostgres.CreateDatabaseAsync(CancellationToken);
        await using PostgresDatabase observer = await SharedPostgres.CreateDatabaseAsync(CancellationToken);
        using IContainer product = Build();
        ILifetimeScope tenant = product.BeginTenantScope(Options(database));
        await tenant.Resolve<IStorageDatabase>().MigrateAsync(CancellationToken);
        await AddNoteAsync(tenant, 1, "keeps a connection in the pool");
        (await ConnectionsToAsync(database, observer)).Should().BePositive("the pool keeps an idle connection");

        await tenant.DisposeAsync();

        // The server ends a session a moment after its socket closed; wait for that, not for a time.
        long left = await ConnectionsToAsync(database, observer);
        for (int attempt = 0; left > 0 && attempt < 200; attempt++)
        {
            await Task.Delay(TimeSpan.FromMilliseconds(50), CancellationToken);
            left = await ConnectionsToAsync(database, observer);
        }

        left.Should().Be(0);
    }

    [TestMethod]
    public async Task Save_OfAValueAnotherRowHoldsInAUniqueIndex_ThrowsEntityAlreadyExists()
    {
        await using PostgresDatabase database = await SharedPostgres.CreateDatabaseAsync(CancellationToken);
        using IContainer product = Build(Options(database));
        await product.Resolve<IStorageDatabase>().MigrateAsync(CancellationToken);
        await AddNoteAsync(product, 1, "taken");

        Func<Task> act = () => AddNoteAsync(product, 2, "taken");

        (await act.Should().ThrowAsync<EntityAlreadyExistsException>())
            .WithInnerException<DbUpdateException>()
            .WithInnerException<PostgresException>();
        (await TextsAsync(product)).Should().Equal("taken");
    }

    [TestMethod]
    public async Task Statement_WithALoggerFactoryInTheContainer_IsLoggedThereWithoutItsParameterValues()
    {
        await using PostgresDatabase database = await SharedPostgres.CreateDatabaseAsync(CancellationToken);
        var entries = new RecordingLoggerProvider();
        using ILoggerFactory loggers = LoggerFactory.Create(logging => logging
            .SetMinimumLevel(LogLevel.Debug)
            .AddProvider(entries));
        using IContainer product = Build(
            Options(database),
            builder => builder.RegisterInstance(loggers).As<ILoggerFactory>().ExternallyOwned());
        await product.Resolve<IStorageDatabase>().MigrateAsync(CancellationToken);

        await AddNoteAsync(product, 1, "a-text-no-log-line-may-quote");

        entries.Entries.Should().Contain(entry =>
            entry.Category == "Microsoft.EntityFrameworkCore.Database.Command"
            && entry.Message.Contains("INSERT INTO \"Notes\"", StringComparison.Ordinal));
        entries.Entries.Should().NotContain(entry =>
            entry.Message.Contains("a-text-no-log-line-may-quote", StringComparison.Ordinal));
    }

    [TestMethod]
    public async Task Transaction_WithARetryingExecutionStrategy_IsRefusedByEfCore()
    {
        // What docs/storage.md says about EnableRetryOnFailure: the transaction seam begins the
        // transaction itself, and a retrying strategy cannot replay a transaction it did not begin.
        await using PostgresDatabase database = await SharedPostgres.CreateDatabaseAsync(CancellationToken);
        var builder = new ContainerBuilder();
        builder.RegisterModule(new StorageFoundationModule<NotesDbContext>());
        builder.RegisterType<NoteRowModel>().As<IModelConfiguration>();
        builder.RegisterModule(new PostgresStorageModule<NotesDbContext>
        {
            ConfigureProvider = provider => provider.EnableRetryOnFailure(),
        });
        Options(database)(builder);
        await using IContainer product = builder.Build();
        await product.Resolve<IStorageDatabase>().MigrateAsync(CancellationToken);
        await using ILifetimeScope work = product.BeginLifetimeScope();
        var transaction = work.Resolve<ITransaction>();

        Func<Task> act = () => transaction.InvokeAsync(
            async () =>
            {
                DbContext context = work.Resolve<Func<DbContext>>()();
                context.Add(new NoteRow { Id = 1, Text = "never stored" });
                await context.SaveChangesAsync(CancellationToken);
            },
            CancellationToken);

        (await act.Should().ThrowAsync<InvalidOperationException>())
            .WithMessage("*does not support user-initiated transactions*");
        (await TextsAsync(product)).Should().BeEmpty();
    }

    private async Task AddNoteAsync(ILifetimeScope scope, int id, string text)
    {
        await using ILifetimeScope work = scope.BeginLifetimeScope();
        NotesDbContext context = work.Resolve<NotesDbContext>();
        context.Add(new NoteRow { Id = id, Text = text });
        await context.SaveChangesAsync(CancellationToken);
    }

    private async Task<List<string>> TextsAsync(ILifetimeScope scope)
    {
        await using ILifetimeScope work = scope.BeginLifetimeScope();
        return await work.Resolve<NotesDbContext>().Set<NoteRow>()
            .OrderBy(note => note.Id)
            .Select(note => note.Text)
            .ToListAsync(CancellationToken);
    }

    /// <summary>
    /// How many sessions the server holds on <paramref name="database"/>, asked through a
    /// connection to another database that is not pooled, so the question adds none.
    /// </summary>
    private async Task<long> ConnectionsToAsync(PostgresDatabase database, PostgresDatabase observer)
    {
        string unpooled = new NpgsqlConnectionStringBuilder(observer.ConnectionString) { Pooling = false }
            .ConnectionString;
        await using var connection = new NpgsqlConnection(unpooled);
        await connection.OpenAsync(CancellationToken);
        await using var command = new NpgsqlCommand(
            "SELECT count(*) FROM pg_stat_activity WHERE datname = @name", connection);
        command.Parameters.AddWithValue("name", database.Name);
        object? count = await command.ExecuteScalarAsync(CancellationToken);
        return count is long sessions
            ? sessions
            : throw new InvalidOperationException($"The server answered {count ?? "null"}, not a count.");
    }

    private static Action<ContainerBuilder> Options(PostgresDatabase database)
        => builder => builder.RegisterInstance(
            new PostgresStorageOptions { ConnectionString = database.ConnectionString });

    /// <summary>A product's container: the test module and what the test adds, owned by the test.</summary>
    private static IContainer Build(params Action<ContainerBuilder>[] registrations)
        => BuildContainer(builder =>
        {
            foreach (Action<ContainerBuilder> registration in registrations)
            {
                registration(builder);
            }
        });
}
