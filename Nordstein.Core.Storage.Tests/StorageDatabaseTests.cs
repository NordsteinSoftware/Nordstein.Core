using System.Data.Common;
using Autofac;
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Nordstein.Core.Common.Tenancy;
using Nordstein.Core.Testing;

namespace Nordstein.Core.Storage.Tests;

/// <summary>
/// <see cref="IStorageDatabase"/> without a server: the in-memory provider, which has no
/// migrations, and the PostgreSQL provider pointed at a port nothing listens on. What needs a
/// real PostgreSQL (applying migrations, several nodes at once) is in the PostgreSQL-backed
/// tests.
/// </summary>
[TestClass]
public sealed class StorageDatabaseTests : BaseTest<Module>
{
    // The local port 1 answers nothing: a connection is refused at once, no name is resolved and
    // nothing leaves the machine.
    private const string NothingListens = "Host=127.0.0.1;Port=1;Database=nothing;Username=nobody;Timeout=2";

    [TestMethod]
    public async Task MigrateAsync_OnAProviderWithoutMigrations_CreatesTheSchemaFromTheModel()
    {
        using IContainer container = Build(InMemory("seeded"));
        var database = container.Resolve<IStorageDatabase>();
        (await CountRowsAsync(container)).Should().Be(0, "nothing created the schema and its seed yet");

        await database.MigrateAsync(CancellationToken);

        (await CountRowsAsync(container)).Should().Be(1, "the model seeds one row when the schema is created");
    }

    [TestMethod]
    public async Task MigrateAsync_CalledAgain_ChangesNothing()
    {
        using IContainer container = Build(InMemory("seeded-twice"));
        var database = container.Resolve<IStorageDatabase>();
        await database.MigrateAsync(CancellationToken);

        await database.MigrateAsync(CancellationToken);

        (await CountRowsAsync(container)).Should().Be(1);
    }

    [TestMethod]
    public async Task MigrateAsync_RelationalModelWithoutAMigration_IsRefusedBeforeTheDatabaseIsTouched()
    {
        using IContainer container = Build(Postgres(NothingListens));
        var database = container.Resolve<IStorageDatabase>();

        Func<Task> act = () => database.MigrateAsync(CancellationToken);

        (await act.Should().ThrowAsync<InvalidOperationException>())
            .WithMessage("No migration of SeededDbContext was found*MigrationsAssembly*");
    }

    [TestMethod]
    public async Task MigrateAsync_RelationalModelWithoutTablesAndWithoutMigrations_IsNotRefused()
    {
        // A context that maps nothing needs no migration. The call goes on to the database, which
        // does not answer here.
        using IContainer container = Build(Postgres(NothingListens), withModel: false);
        var database = container.Resolve<IStorageDatabase>();

        Func<Task> act = () => database.MigrateAsync(CancellationToken);

        await act.Should().ThrowAsync<DbException>();
    }

    [TestMethod]
    public async Task MigrateAsync_RelationalModelOfViewsOnlyWithoutMigrations_IsNotRefused()
    {
        // A view is not created by a migration, so a model of views needs none.
        using IContainer container = Build(
            builder =>
            {
                Postgres(NothingListens)(builder);
                builder.RegisterType<SeededViewModel>().As<IModelConfiguration>();
            },
            withModel: false);
        var database = container.Resolve<IStorageDatabase>();

        Func<Task> act = () => database.MigrateAsync(CancellationToken);

        await act.Should().ThrowAsync<DbException>();
    }

    [TestMethod]
    public async Task MigrateAsync_RelationalModelOfTablesExcludedFromMigrationsWithoutMigrations_IsNotRefused()
    {
        // A table another party creates (the model says so) needs no migration of this context.
        using IContainer container = Build(
            builder =>
            {
                Postgres(NothingListens)(builder);
                builder.RegisterType<ForeignTableModel>().As<IModelConfiguration>();
            },
            withModel: false);
        var database = container.Resolve<IStorageDatabase>();

        Func<Task> act = () => database.MigrateAsync(CancellationToken);

        await act.Should().ThrowAsync<DbException>();
    }

    [TestMethod]
    public async Task CanConnectAsync_OnAProviderWithoutAServer_ReturnsTrue()
    {
        using IContainer container = Build(InMemory("reachable"));

        bool answers = await container.Resolve<IStorageDatabase>().CanConnectAsync(CancellationToken);

        answers.Should().BeTrue();
    }

    [TestMethod]
    public async Task CanConnectAsync_WhenTheDatabaseDoesNotAnswer_ReturnsFalse()
    {
        using IContainer container = Build(Postgres(NothingListens));

        bool answers = await container.Resolve<IStorageDatabase>().CanConnectAsync(CancellationToken);

        answers.Should().BeFalse();
    }

    [TestMethod]
    public async Task CanConnectAsync_Cancelled_Throws()
    {
        using IContainer container = Build(Postgres(NothingListens));
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();

        Func<Task> act = () => container.Resolve<IStorageDatabase>().CanConnectAsync(cancelled.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
    }

    [TestMethod]
    public async Task EveryCall_WorksOnAContextOfItsOwnAndDisposesIt()
    {
        using IContainer container = Build(InMemory("disposed"));
        var database = container.Resolve<IStorageDatabase>();
        var contexts = container.Resolve<ContextCount>();

        await database.MigrateAsync(CancellationToken);
        await database.CanConnectAsync(CancellationToken);

        contexts.Created.Should().Be(2);
        contexts.Disposed.Should().Be(2, "a host resolves the service from the container, which would keep them");
    }

    [TestMethod]
    public async Task MigrateAsync_ResolvedInATenantScope_MigratesThatTenantsDatabase()
    {
        using IContainer container = Build(InMemory("of-the-container"));
        using ILifetimeScope north = container.BeginTenantScope(InMemory("of-the-north"));
        using ILifetimeScope south = container.BeginTenantScope(InMemory("of-the-south"));

        await north.Resolve<IStorageDatabase>().MigrateAsync(CancellationToken);

        (await CountRowsAsync(north)).Should().Be(1);
        (await CountRowsAsync(south)).Should().Be(0);
        (await CountRowsAsync(container)).Should().Be(0);
    }

    [TestMethod]
    public async Task Foundation_RegistersTheDatabaseOfItsContext()
    {
        IServiceProvider services = GetServices();
        var database = services.GetRequiredService<IStorageDatabase>();

        await database.MigrateAsync(CancellationToken);

        (await database.CanConnectAsync(CancellationToken)).Should().BeTrue();
    }

    private async Task<int> CountRowsAsync(ILifetimeScope scope)
    {
        using ILifetimeScope work = scope.BeginLifetimeScope();
        return await work.Resolve<SeededDbContext>().Set<SeededRow>().CountAsync(CancellationToken);
    }

    private static IContainer Build(Action<ContainerBuilder> options, bool withModel = true)
    {
        var builder = new ContainerBuilder();
        builder.RegisterModule(new StorageFoundationModule<SeededDbContext>());
        builder.RegisterType<ContextCount>().SingleInstance();
        if (withModel)
        {
            builder.RegisterType<SeededRowModel>().As<IModelConfiguration>();
        }

        options(builder);
        return builder.Build();
    }

    private static Action<ContainerBuilder> InMemory(string name)
    {
        // The name is fixed before the options are registered: every context of one scope must
        // name the same database.
        string database = $"core-storage-database-{name}-{Guid.NewGuid()}";
        return builder => builder.RegisterInstance(new DbContextOptionsBuilder<SeededDbContext>()
            .UseInMemoryDatabase(database)
            .Options);
    }

    private static Action<ContainerBuilder> Postgres(string connectionString)
        => builder => builder.RegisterInstance(new DbContextOptionsBuilder<SeededDbContext>()
            .UseNpgsql(connectionString)
            // The tests build this context with and without its model.
            .EnableServiceProviderCaching(false)
            .Options);

    /// <summary>A row the model seeds, so that a created schema can be told from a missing one.</summary>
    private sealed class SeededRow
    {
        public int Id { get; init; }

        public required string Name { get; init; }
    }

    private sealed class SeededRowModel : IModelConfiguration
    {
        public void CreateModel(ModelBuilder builder)
            => builder.Entity<SeededRow>(row =>
            {
                row.ToTable("SeededRows");
                row.HasKey(seeded => seeded.Id);
                row.HasData(new SeededRow { Id = 1, Name = "seeded" });
            });
    }

    private sealed class SeededViewModel : IModelConfiguration
    {
        public void CreateModel(ModelBuilder builder)
            => builder.Entity<SeededRow>(row =>
            {
                row.HasNoKey();
                row.ToView("SeededRowsView");
            });
    }

    private sealed class ForeignTableModel : IModelConfiguration
    {
        public void CreateModel(ModelBuilder builder)
            => builder.Entity<SeededRow>(row =>
            {
                row.ToTable("RowsOfAnotherParty", table => table.ExcludeFromMigrations());
                row.HasKey(seeded => seeded.Id);
            });
    }

    /// <summary>How many contexts were created and disposed in one container.</summary>
    private sealed class ContextCount
    {
        private int created;
        private int disposed;

        public int Created => Volatile.Read(ref created);

        public int Disposed => Volatile.Read(ref disposed);

        public void NoteCreated() => Interlocked.Increment(ref created);

        public void NoteDisposed() => Interlocked.Increment(ref disposed);
    }

    private sealed class SeededDbContext : NordsteinDbContext
    {
        private readonly ContextCount count;

        public SeededDbContext(
            IEnumerable<IModelConfiguration> configurations,
            DbContextOptions<SeededDbContext> options,
            ContextCount count)
            : base(configurations, options)
        {
            this.count = count;
            count.NoteCreated();
        }

        public override void Dispose()
        {
            count.NoteDisposed();
            base.Dispose();
        }

        public override async ValueTask DisposeAsync()
        {
            count.NoteDisposed();
            await base.DisposeAsync();
        }
    }
}
