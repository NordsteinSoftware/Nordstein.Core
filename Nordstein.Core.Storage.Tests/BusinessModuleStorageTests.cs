using System.Reflection;
using Autofac;
using Autofac.Core;
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Storage;
using Nordstein.Core.Common.Modules;
using Nordstein.Core.Domain;

namespace Nordstein.Core.Storage.Tests;

/// <summary>
/// The storage part of a business module's declaration, and the storage foundation of a product
/// that is composed of modules (ADR 0011).
/// </summary>
[TestClass]
public sealed class BusinessModuleStorageTests
{
    public required TestContext TestContext { get; init; }

    [TestMethod]
    public async Task UseStorage_InABusinessModule_BringsItsRepositoriesAndPlacesItsTablesInItsSchema()
    {
        using IContainer container = Build(builder =>
        {
            builder.RegisterModule(new StorageFoundationModule<ModularDbContext>());
            builder.RegisterModule(new StorageModule("things", typeof(Module).Assembly));
        });
        IRepository<ITestThing> things = container.Resolve<IRepository<ITestThing>>();

        ITestThing added = await things.AddAsync(NewThing("first"), TestContext.CancellationToken);
        ITestThing read = await container.Resolve<IRepository<ITestThing>>().GetAsync(added.Id, TestContext.CancellationToken);

        read.Name.Should().Be("first");
        using ModularDbContext context = container.Resolve<ModularDbContext>();
        context.Model.FindEntityType(typeof(TestThingEntity))?.GetSchema().Should().Be("things");
        container.Resolve<IBusinessModuleCatalog>().Modules.Select(module => module.Key).Should().Equal("things");
    }

    [TestMethod]
    public void UseStorage_ReturnsTheDeclaration_SoThatPartsChain()
    {
        var module = new StorageModule("things", typeof(Module).Assembly);
        using IContainer container = Build(builder =>
        {
            builder.RegisterModule(new StorageFoundationModule<ModularDbContext>());
            builder.RegisterModule(module);
        });

        module.Returned.Should().BeSameAs(module.Given);
    }

    [TestMethod]
    public void UseStorage_OfOneAssemblyByTwoModules_IsRefused()
    {
        Action act = () => Build(builder =>
        {
            builder.RegisterModule(new StorageFoundationModule<ModularDbContext>());
            builder.RegisterModule(new StorageModule("things", typeof(Module).Assembly));
            builder.RegisterModule(new StorageModule("others", typeof(Module).Assembly));
        }).Dispose();

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*business module 'things'*business module 'others'*");
    }

    [TestMethod]
    public void UseStorage_OfAnAssemblyTheFoundationDiscovers_IsRefused()
    {
        Action act = () => Build(builder =>
        {
            builder.RegisterModule(new StorageFoundationModule<ModularDbContext>(typeof(Module).Assembly));
            builder.RegisterModule(new StorageModule("things", typeof(Module).Assembly));
        }).Dispose();

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*the product, outside every business module*business module 'things'*");
    }

    [TestMethod]
    public void UseStorage_BeforeTheFoundationDiscoversTheSameAssembly_IsRefusedToo()
    {
        Action act = () => Build(builder =>
        {
            builder.RegisterModule(new StorageModule("things", typeof(Module).Assembly));
            builder.RegisterModule(new StorageFoundationModule<ModularDbContext>(typeof(Module).Assembly));
        }).Dispose();

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*business module 'things'*the product, outside every business module*");
    }

    [TestMethod]
    public void UseStorage_WithoutTheFoundation_LeavesTheRepositoriesWithoutAContext()
    {
        using IContainer container = Build(builder =>
            builder.RegisterModule(new StorageModule("things", typeof(Module).Assembly)));

        Action act = () => container.Resolve<IRepository<ITestThing>>();

        act.Should().Throw<DependencyResolutionException>();
    }

    [TestMethod]
    public void UseStorage_NullDeclaration_Throws()
    {
#pragma warning disable CS8625 // WHY: the guard under test is reachable only with the null the annotations forbid.
        Action act = () => BusinessModuleStorageExtensions.UseStorage(null, typeof(Module).Assembly);
#pragma warning restore CS8625

        act.Should().Throw<ArgumentNullException>().WithParameterName("module");
    }

    [TestMethod]
    public void UseStorage_NullAssembly_Throws()
    {
#pragma warning disable CS8625 // WHY: the guard under test is reachable only with the null the annotations forbid.
        Action act = () => Build(builder => builder.RegisterModule(new StorageModule("things", null))).Dispose();
#pragma warning restore CS8625

        act.Should().Throw<ArgumentNullException>().WithParameterName("storageAssembly");
    }

    [TestMethod]
    public void UseStorage_NullAdditionalEntities_AreTakenAsNone()
    {
#pragma warning disable CS8625 // WHY: the tolerance under test is reachable only with the null the annotations forbid.
        var module = new StorageModule("things", typeof(Module).Assembly, null);
#pragma warning restore CS8625

        using IContainer container = Build(builder =>
        {
            builder.RegisterModule(new StorageFoundationModule<ModularDbContext>());
            builder.RegisterModule(module);
        });

        container.IsRegistered<IRepository<ITestThing>>().Should().BeTrue();
    }

    [TestMethod]
    public void Foundation_WithoutAnAssembly_BringsTheContextAndTheTransactionAndNoEntity()
    {
        using IContainer container = Build(builder =>
            builder.RegisterModule(new StorageFoundationModule<ModularDbContext>()));

        container.IsRegistered<ITransaction>().Should().BeTrue();
        container.IsRegistered<ModularDbContext>().Should().BeTrue();
        container.IsRegistered<IRepository<ITestThing>>().Should().BeFalse();
        using ModularDbContext context = container.Resolve<ModularDbContext>();
        context.Model.GetEntityTypes().Should().BeEmpty();
    }

    [TestMethod]
    public void Foundation_RegisteredTwiceForOneAssembly_RegistersEverythingOnce()
    {
        using IContainer container = Build(builder =>
        {
            builder.RegisterModule(new StorageFoundationModule<ModularDbContext>(typeof(Module).Assembly));
            builder.RegisterModule(new StorageFoundationModule<ModularDbContext>(typeof(Module).Assembly));
        });

        container.Resolve<IEnumerable<ITransaction>>().Should().ContainSingle();
        container.Resolve<IEnumerable<IRepository<ITestThing>>>().Should().ContainSingle();
        container.Resolve<IEnumerable<IModelConfiguration>>().Select(configuration => configuration.GetType())
            .Should().OnlyHaveUniqueItems();
    }

    [TestMethod]
    public void Foundation_ForASecondContextType_IsRefused()
    {
        Action act = () => Build(builder =>
        {
            builder.RegisterModule(new StorageFoundationModule<ModularDbContext>());
            builder.RegisterModule(new StorageFoundationModule<TestDbContext>());
        }).Dispose();

        act.Should().Throw<InvalidOperationException>().WithMessage("*ModularDbContext*TestDbContext*one context*");
    }

    [TestMethod]
    public void Foundation_RegisteredInTheCallbacksOfTwoSiblingScopes_WorksInEach()
    {
        using IContainer container = Build(_ => { });
        using ILifetimeScope first = container.BeginLifetimeScope(builder =>
            builder.RegisterModule(new StorageFoundationModule<ModularDbContext>(typeof(Module).Assembly)));
        using ILifetimeScope second = container.BeginLifetimeScope(builder =>
            builder.RegisterModule(new StorageFoundationModule<ModularDbContext>(typeof(Module).Assembly)));

        first.Resolve<IEnumerable<IRepository<ITestThing>>>().Should().ContainSingle();
        second.Resolve<IEnumerable<IRepository<ITestThing>>>().Should().ContainSingle();
        container.IsRegistered<IRepository<ITestThing>>().Should().BeFalse();
    }

    [TestMethod]
    public void Foundation_RegisteredAgainInChildScopesOfAContainerThatHasIt_AddsNothingTwice()
    {
        using IContainer container = Build(builder =>
            builder.RegisterModule(new StorageFoundationModule<ModularDbContext>(typeof(Module).Assembly)));
        using ILifetimeScope first = container.BeginLifetimeScope(builder =>
            builder.RegisterModule(new StorageFoundationModule<ModularDbContext>(typeof(Module).Assembly)));
        using ILifetimeScope second = container.BeginLifetimeScope(builder =>
            builder.RegisterModule(new StorageFoundationModule<ModularDbContext>(typeof(Module).Assembly)));

        first.Resolve<IEnumerable<IRepository<ITestThing>>>().Should().ContainSingle();
        second.Resolve<IEnumerable<IRepository<ITestThing>>>().Should().ContainSingle();
        second.Resolve<IEnumerable<ITransaction>>().Should().ContainSingle();
    }

    [TestMethod]
    public void Foundation_OfAnAssemblyInTwoSiblingScopesBelowAFoundationWithoutEntities_WorksInEach()
    {
        // What the first scope registers must not count as registered for its sibling.
        using IContainer container = Build(builder =>
            builder.RegisterModule(new StorageFoundationModule<ModularDbContext>()));
        using ILifetimeScope first = container.BeginLifetimeScope(builder =>
            builder.RegisterModule(new StorageFoundationModule<ModularDbContext>(typeof(Module).Assembly)));
        using ILifetimeScope second = container.BeginLifetimeScope(builder =>
            builder.RegisterModule(new StorageFoundationModule<ModularDbContext>(typeof(Module).Assembly)));

        first.Resolve<IEnumerable<IRepository<ITestThing>>>().Should().ContainSingle();
        second.Resolve<IEnumerable<IRepository<ITestThing>>>().Should().ContainSingle();
    }

    [TestMethod]
    public void Foundation_AddingAnEntityInTwoSiblingScopesOfAContainerThatHasTheAssembly_AddsItInEach()
    {
        // The container's record of what is registered must not be changed by a child scope:
        // the sibling would take the first scope's entity for registered and leave it out.
        using IContainer container = Build(builder =>
            builder.RegisterModule(new StorageFoundationModule<ModularDbContext>(typeof(Module).Assembly)));
        using ILifetimeScope first = container.BeginLifetimeScope(builder => builder.RegisterModule(
            new StorageFoundationModule<ModularDbContext>(typeof(Module).Assembly, typeof(TestJoinRow))));
        using ILifetimeScope second = container.BeginLifetimeScope(builder => builder.RegisterModule(
            new StorageFoundationModule<ModularDbContext>(typeof(Module).Assembly, typeof(TestJoinRow))));

        first.Resolve<IEnumerable<IModelConfiguration>>().OfType<TestJoinRowConfiguration>().Should().ContainSingle();
        second.Resolve<IEnumerable<IModelConfiguration>>().OfType<TestJoinRowConfiguration>().Should().ContainSingle();
        container.Resolve<IEnumerable<IModelConfiguration>>().OfType<TestJoinRowConfiguration>().Should().BeEmpty();
    }

    private static IContainer Build(Action<ContainerBuilder> configure)
    {
        var builder = new ContainerBuilder();
        builder.RegisterModule<TestSupportModule>();

        // No shared service provider and a database root of the container's own: the provider
        // caches one model per context type in a shared provider, and these tests build the model
        // of one context type with and without business modules.
        var root = new InMemoryDatabaseRoot();
        builder.Register<DbContextOptions<ModularDbContext>>(_ => new DbContextOptionsBuilder<ModularDbContext>()
            .UseInMemoryDatabase("core-storage-modules", root)
            .EnableServiceProviderCaching(false)
            .ConfigureWarnings(warnings => warnings.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options).SingleInstance();
        configure(builder);
        return builder.Build();
    }

    private static ITestThing NewThing(string name)
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        return new TestThing { Id = Guid.NewGuid(), CreatedAt = now, UpdatedAt = now, Name = name };
    }

    private sealed class StorageModule : BusinessModule
    {
        private readonly Assembly storageAssembly;
        private readonly Type[] additionalEntities;

        public StorageModule(string key, Assembly storageAssembly, params Type[] additionalEntities)
            : base(key)
        {
            this.storageAssembly = storageAssembly;
            this.additionalEntities = additionalEntities;
        }

        public IBusinessModuleBuilder? Given { get; private set; }

        public IBusinessModuleBuilder? Returned { get; private set; }

        protected override void Declare(IBusinessModuleBuilder module)
        {
            Given = module;
            Returned = module.UseStorage(storageAssembly, additionalEntities);
        }
    }

    private sealed class ModularDbContext : NordsteinDbContext
    {
        public ModularDbContext(IEnumerable<IModelConfiguration> configurations, DbContextOptions<ModularDbContext> options)
            : base(configurations, options)
        {
        }
    }
}
