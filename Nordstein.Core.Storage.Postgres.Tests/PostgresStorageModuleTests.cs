using System.Data.Common;
using Autofac;
using Autofac.Core;
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Logging;
using Nordstein.Core.Common.Tenancy;
using Nordstein.Core.Storage.Postgres.Tests.Internal;
using Nordstein.Core.Testing;
using Nordstein.Core.Testing.Logging;
using Npgsql;

namespace Nordstein.Core.Storage.Postgres.Tests;

/// <summary>
/// The wiring of <see cref="PostgresStorageModule{TContext}"/>, without a server: building a pool
/// opens no connection, and the local port 1 answers nothing, so nothing leaves the machine. What
/// needs a real PostgreSQL is in <see cref="PostgresStorageModuleDatabaseTests"/>.
/// </summary>
[TestClass]
public sealed class PostgresStorageModuleTests : BaseTest<Module>
{
    private const string NothingListens = "Host=127.0.0.1;Port=1;Database=nothing;Username=nobody;Timeout=2";

    [TestMethod]
    public void Context_WithRegisteredOptions_IsOnThePostgresProviderAndThatDatabase()
    {
        using IContainer container = Build(Options(NothingListens));
        using ILifetimeScope work = container.BeginLifetimeScope();

        NotesDbContext context = work.Resolve<NotesDbContext>();

        context.Database.IsNpgsql().Should().BeTrue();
        DbConnection connection = context.Database.GetDbConnection();
        connection.DataSource.Should().Contain("127.0.0.1");
        connection.Database.Should().Be("nothing");
    }

    [TestMethod]
    public void Context_WithoutRegisteredOptions_FailsAndSaysWhereToRegisterThem()
    {
        using IContainer container = Build();
        using ILifetimeScope work = container.BeginLifetimeScope();

        Action act = () => work.Resolve<NotesDbContext>();

        act.Should().Throw<DependencyResolutionException>()
            .WithInnerException<InvalidOperationException>()
            .WithMessage("No PostgresStorageOptions is registered here*on the container*in each tenant scope*");
    }

    [TestMethod]
    [DataRow("")]
    [DataRow("   ")]
    public void Context_WithOptionsThatNameNoConnectionString_Fails(string connectionString)
    {
        using IContainer container = Build(Options(connectionString));
        using ILifetimeScope work = container.BeginLifetimeScope();

        Action act = () => work.Resolve<NotesDbContext>();

        act.Should().Throw<DependencyResolutionException>()
            .WithInnerException<InvalidOperationException>()
            .WithMessage("The registered PostgresStorageOptions name no connection string.");
    }

    [TestMethod]
    public void Context_WithAConnectionStringTheDriverCannotRead_FailsWithoutQuotingAValueOfIt()
    {
        using IContainer container = Build(Options("Host=127.0.0.1;Password=s3cret-value;NoSuchKeyword=1"));
        using ILifetimeScope work = container.BeginLifetimeScope();

        Action act = () => work.Resolve<NotesDbContext>();

        DependencyResolutionException failure = act.Should().Throw<DependencyResolutionException>().Which;
        failure.InnerException.Should().BeOfType<ArgumentException>();
        failure.ToString().Should().NotContain("s3cret-value");
    }

    [TestMethod]
    public void Pool_WithoutTenantScopes_IsOneForTheContainer()
    {
        using IContainer container = Build(Options(NothingListens));
        using ILifetimeScope first = container.BeginLifetimeScope();
        using ILifetimeScope second = container.BeginLifetimeScope();

        PoolOf(first).Should().BeSameAs(PoolOf(second)).And.BeSameAs(PoolOf(container));
        first.Resolve<DbContextOptions<NotesDbContext>>()
            .Should().BeSameAs(second.Resolve<DbContextOptions<NotesDbContext>>());
    }

    [TestMethod]
    public void Pool_InTenantScopes_IsOnePerTenantOnThatTenantsDatabase()
    {
        using IContainer container = Build();
        using ILifetimeScope north = container.BeginTenantScope(Options(NothingListens.Replace("nothing", "north")));
        using ILifetimeScope south = container.BeginTenantScope(Options(NothingListens.Replace("nothing", "south")));
        using ILifetimeScope northWork = north.BeginLifetimeScope();
        using ILifetimeScope southWork = south.BeginLifetimeScope();

        northWork.Resolve<NotesDbContext>().Database.GetDbConnection().Database.Should().Be("north");
        southWork.Resolve<NotesDbContext>().Database.GetDbConnection().Database.Should().Be("south");
        PoolOf(northWork).Should().BeSameAs(PoolOf(north)).And.NotBeSameAs(PoolOf(south));
    }

    [TestMethod]
    public void Pool_OutsideEveryTenantScopeWhenOnlyTenantsHaveOptions_IsRefused()
    {
        using IContainer container = Build();
        using ILifetimeScope north = container.BeginTenantScope(Options(NothingListens));
        using ILifetimeScope outside = container.BeginLifetimeScope();

        Action act = () => outside.Resolve<NotesDbContext>();

        act.Should().Throw<DependencyResolutionException>()
            .WithInnerException<InvalidOperationException>()
            .WithMessage("No PostgresStorageOptions is registered here*");
    }

    [TestMethod]
    public void Pool_OfATenant_IsDisposedWithItsScopeAndNoOtherIs()
    {
        using IContainer container = Build(Options(NothingListens));
        ILifetimeScope north = container.BeginTenantScope(Options(NothingListens));
        NpgsqlDataSource ofTheNorth = PoolOf(north);
        NpgsqlDataSource ofTheContainer = PoolOf(container);

        north.Dispose();

        ((Action)(() => ofTheNorth.CreateConnection().Open())).Should().Throw<ObjectDisposedException>();
        ((Action)(() => ofTheContainer.CreateConnection())).Should().NotThrow();
    }

    [TestMethod]
    public async Task Pool_OfTheContainer_IsDisposedWithIt()
    {
        IContainer container = Build(Options(NothingListens));
        NpgsqlDataSource pool = PoolOf(container);

        await container.DisposeAsync();

        ((Action)(() => pool.CreateConnection().Open())).Should().Throw<ObjectDisposedException>();
    }

    [TestMethod]
    public void ConfigureDataSource_ChangesThePoolBeforeItIsBuilt()
    {
        using IContainer container = Build(
            Options(NothingListens),
            new PostgresStorageModule<NotesDbContext>
            {
                ConfigureDataSource = pool => pool.ConnectionStringBuilder.ApplicationName = "notes-of-a-test",
            });
        using ILifetimeScope work = container.BeginLifetimeScope();

        string connectionString = work.Resolve<NotesDbContext>().Database.GetDbConnection().ConnectionString;

        connectionString.Should().Contain("Application Name=notes-of-a-test");
    }

    [TestMethod]
    public void ConfigureProvider_ChangesTheOptionsOfTheProvider()
    {
        using IContainer container = Build(
            Options(NothingListens),
            new PostgresStorageModule<NotesDbContext>
            {
                ConfigureProvider = provider => provider.MigrationsHistoryTable("history", "core"),
            });

        RelationalOptionsExtension provider = RelationalOptionsExtension.Extract(
            container.Resolve<DbContextOptions<NotesDbContext>>());

        provider.MigrationsHistoryTableName.Should().Be("history");
        provider.MigrationsHistoryTableSchema.Should().Be("core");
    }

    [TestMethod]
    public void ConfigureContext_ChangesTheOptionsAfterTheProviderIsSet()
    {
        var interceptor = new NothingIntercepted();
        bool providerWasSet = false;
        using IContainer container = Build(
            Options(NothingListens),
            new PostgresStorageModule<NotesDbContext>
            {
                ConfigureContext = options =>
                {
                    providerWasSet = options.Options.Extensions.OfType<RelationalOptionsExtension>().Any();
                    options.AddInterceptors(interceptor);
                },
            });

        CoreOptionsExtension? core = container.Resolve<DbContextOptions<NotesDbContext>>()
            .FindExtension<CoreOptionsExtension>();

        providerWasSet.Should().BeTrue();
        core.Should().NotBeNull();
        core.Interceptors.Should().ContainSingle().Which.Should().BeSameAs(interceptor);
    }

    [TestMethod]
    public async Task Logging_WithALoggerFactoryInTheContainer_IsWhereTheDriverAndEfCoreLog()
    {
        var entries = new RecordingLoggerProvider();
        using ILoggerFactory loggers = LoggerFactory.Create(logging => logging
            .SetMinimumLevel(LogLevel.Trace)
            .AddProvider(entries));
        using IContainer container = Build(
            Options(NothingListens),
            configure: builder => builder.RegisterInstance(loggers).As<ILoggerFactory>().ExternallyOwned());

        bool answers = await container.Resolve<IStorageDatabase>().CanConnectAsync(CancellationToken);

        answers.Should().BeFalse();
        container.Resolve<DbContextOptions<NotesDbContext>>()
            .FindExtension<CoreOptionsExtension>()
            .Should().NotBeNull()
            .And.Subject.As<CoreOptionsExtension>().LoggerFactory.Should().BeSameAs(loggers);
        entries.Entries.Should().Contain(entry => entry.Category.StartsWith("Npgsql.", StringComparison.Ordinal));
        entries.Entries.Should().Contain(
            entry => entry.Category.StartsWith("Microsoft.EntityFrameworkCore.", StringComparison.Ordinal));
    }

    [TestMethod]
    public void Logging_WithoutALoggerFactoryInTheContainer_IsLeftAsEfCoreHasIt()
    {
        using IContainer container = Build(Options(NothingListens));

        CoreOptionsExtension? core = container.Resolve<DbContextOptions<NotesDbContext>>()
            .FindExtension<CoreOptionsExtension>();

        core.Should().NotBeNull();
        core.LoggerFactory.Should().BeNull();
    }

    [TestMethod]
    public async Task Module_BesideTheFoundation_AnswersForTheDatabase()
    {
        IServiceProvider services = GetServices(Options(NothingListens));
        var database = (IStorageDatabase?)services.GetService(typeof(IStorageDatabase));

        database.Should().NotBeNull();
        (await database.CanConnectAsync(CancellationToken)).Should().BeFalse();
    }

    [TestMethod]
    public void Model_AcrossTenants_IsBuiltOnce()
    {
        // A pool per tenant must not mean a model per tenant: EF Core keys its services and its
        // model cache by the options, and a product of many tenants would hold as many models.
        using IContainer container = Build();
        using ILifetimeScope north = container.BeginTenantScope(Options(NothingListens.Replace("nothing", "north")));
        using ILifetimeScope south = container.BeginTenantScope(Options(NothingListens.Replace("nothing", "south")));
        using ILifetimeScope northWork = north.BeginLifetimeScope();
        using ILifetimeScope southWork = south.BeginLifetimeScope();

        NotesDbContext ofTheNorth = northWork.Resolve<NotesDbContext>();
        NotesDbContext ofTheSouth = southWork.Resolve<NotesDbContext>();

        ofTheNorth.Model.Should().BeSameAs(ofTheSouth.Model);
    }

    [TestMethod]
    public void Options_RegisteredAfterTheModule_ReplaceItsOwnAndNeedNoConnectionString()
    {
        // A product's test container stacks on its storage module and registers the options of
        // another provider (in memory) after it. The module's pool is then never built.
        DbContextOptions<NotesDbContext> ofTheTest = new DbContextOptionsBuilder<NotesDbContext>()
            .UseNpgsql(NothingListens.Replace("nothing", "of-the-test"))
            .Options;
        using IContainer container = Build(configure: builder => builder.RegisterInstance(ofTheTest));
        using ILifetimeScope work = container.BeginLifetimeScope();

        NotesDbContext context = work.Resolve<NotesDbContext>();

        work.Resolve<DbContextOptions<NotesDbContext>>().Should().BeSameAs(ofTheTest);
        context.Database.GetDbConnection().Database.Should().Be("of-the-test");
    }

    private static NpgsqlDataSource PoolOf(ILifetimeScope scope)
        => scope.ResolveKeyed<NpgsqlDataSource>(typeof(PostgresStorageModule<NotesDbContext>));

    private static Action<ContainerBuilder> Options(string connectionString)
        => builder => builder.RegisterInstance(new PostgresStorageOptions { ConnectionString = connectionString });

    /// <summary>
    /// A container with the foundation, the model and <paramref name="module"/> (the module with
    /// no callback where none is given), owned by the test.
    /// </summary>
    private static IContainer Build(
        Action<ContainerBuilder>? options = null,
        PostgresStorageModule<NotesDbContext>? module = null,
        Action<ContainerBuilder>? configure = null)
    {
        var builder = new ContainerBuilder();
        builder.RegisterModule(new StorageFoundationModule<NotesDbContext>());
        builder.RegisterType<NoteRowModel>().As<IModelConfiguration>();
        builder.RegisterModule(module ?? new PostgresStorageModule<NotesDbContext>());
        options?.Invoke(builder);
        configure?.Invoke(builder);
        return builder.Build();
    }

    private sealed class NothingIntercepted : SaveChangesInterceptor;
}
