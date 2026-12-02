using Autofac;
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Nordstein.Core.Common.Tenancy;
using Nordstein.Core.Domain;
using Nordstein.Core.Testing;

namespace Nordstein.Core.Storage.Tests;

/// <summary>
/// The storage foundation under tenant scopes: each tenant scope names its own database, and the
/// repositories and the cache state of one tenant never reach another's (ADR 0010).
/// </summary>
[TestClass]
public sealed class TenantScopeStorageTests : BaseTest<Module>
{
    [TestMethod]
    public async Task Repositories_InTwoTenantScopes_ReadAndWriteTheirOwnDatabase()
    {
        ILifetimeScope container = GetServices().GetRequiredService<ILifetimeScope>();
        using ILifetimeScope north = container.BeginTenantScope(builder => builder.RegisterInstance(DatabaseOf("north")));
        using ILifetimeScope south = container.BeginTenantScope(builder => builder.RegisterInstance(DatabaseOf("south")));
        using ILifetimeScope northWork = north.BeginLifetimeScope();
        using ILifetimeScope southWork = south.BeginLifetimeScope();
        var northThings = northWork.Resolve<IRepository<ITestThing>>();
        var southThings = southWork.Resolve<IRepository<ITestThing>>();

        ITestThing added = await northThings.AddAsync(NewThing("only in the north"), CancellationToken);

        (await northThings.CountAsync(CancellationToken)).Should().Be(1);
        (await southThings.CountAsync(CancellationToken)).Should().Be(0);
        (await southThings.FindAsync(added.Id, CancellationToken)).Should().BeNull();
        (await container.Resolve<IRepository<ITestThing>>().CountAsync(CancellationToken))
            .Should().Be(0, "the container's own database is a third one");
    }

    [TestMethod]
    public async Task Repositories_InALaterUnitOfWorkOfTheSameTenant_SeeWhatAnEarlierOneStored()
    {
        ILifetimeScope container = GetServices().GetRequiredService<ILifetimeScope>();
        using ILifetimeScope north = container.BeginTenantScope(builder => builder.RegisterInstance(DatabaseOf("north")));
        Guid id;
        using (ILifetimeScope first = north.BeginLifetimeScope())
        {
            id = (await first.Resolve<IRepository<ITestThing>>().AddAsync(NewThing("kept"), CancellationToken)).Id;
        }

        using ILifetimeScope second = north.BeginLifetimeScope();

        (await second.Resolve<IRepository<ITestThing>>().GetAsync(id, CancellationToken)).Name.Should().Be("kept");
    }

    [TestMethod]
    public void EntityCacheVersions_InTwoTenantScopes_IsOnePerTenant()
    {
        ILifetimeScope container = GetServices().GetRequiredService<ILifetimeScope>();
        using ILifetimeScope north = container.BeginTenantScope(builder => builder.RegisterInstance(DatabaseOf("north")));
        using ILifetimeScope south = container.BeginTenantScope(builder => builder.RegisterInstance(DatabaseOf("south")));
        using ILifetimeScope northWork = north.BeginLifetimeScope();

        var ofNorth = north.Resolve<EntityCacheVersions<ITestCachedThing>>();

        northWork.Resolve<EntityCacheVersions<ITestCachedThing>>().Should().BeSameAs(ofNorth);
        south.Resolve<EntityCacheVersions<ITestCachedThing>>().Should().NotBeSameAs(ofNorth);
    }

    [TestMethod]
    public void EntityCacheVersions_WithoutATenantScope_IsOneForTheContainer()
    {
        ILifetimeScope container = GetServices().GetRequiredService<ILifetimeScope>();
        using ILifetimeScope work = container.BeginLifetimeScope();

        work.Resolve<EntityCacheVersions<ITestCachedThing>>()
            .Should().BeSameAs(container.Resolve<EntityCacheVersions<ITestCachedThing>>());
    }

    [TestMethod]
    public async Task Cache_OfOneTenant_IsNotInvalidatedByAWriteOfAnother()
    {
        // The same id in both databases: the worst case for a shared invalidation state.
        ILifetimeScope container = GetServices().GetRequiredService<ILifetimeScope>();
        using ILifetimeScope north = container.BeginTenantScope(builder => builder.RegisterInstance(DatabaseOf("north")));
        using ILifetimeScope south = container.BeginTenantScope(builder => builder.RegisterInstance(DatabaseOf("south")));
        using ILifetimeScope northWork = north.BeginLifetimeScope();
        using ILifetimeScope southWork = south.BeginLifetimeScope();
        var northThings = northWork.Resolve<IRepository<ITestCachedThing>>();
        var southThings = southWork.Resolve<IRepository<ITestCachedThing>>();
        ITestCachedThing shared = NewCachedThing("same id");
        ITestCachedThing inNorth = await northThings.AddAsync(shared, CancellationToken);
        await southThings.AddAsync(shared, CancellationToken);
        await southThings.FindAsync(shared.Id, CancellationToken); // populate the south's cache
        var southCache = southWork.Resolve<IEntityCache<ITestCachedThing>>();
        southCache.TryGet(shared.Id).Should().NotBeNull();

        await northThings.UpdateAsync((TestCachedThing)inNorth with { Name = "renamed in the north" }, CancellationToken);

        ITestCachedThing? stillCached = southCache.TryGet(shared.Id);
        Assert.IsNotNull(stillCached);
        stillCached.Name.Should().Be("same id");
        (await southThings.GetAsync(shared.Id, CancellationToken)).Name.Should().Be("same id");
    }

    private static DbContextOptions<TestDbContext> DatabaseOf(string tenant)
        => new DbContextOptionsBuilder<TestDbContext>()
            .UseInMemoryDatabase("core-storage-tenant-" + tenant + "-" + Guid.NewGuid())
            .ConfigureWarnings(warnings => warnings.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;

    private static ITestThing NewThing(string name)
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        return new TestThing { Id = Guid.NewGuid(), CreatedAt = now, UpdatedAt = now, Name = name };
    }

    private static ITestCachedThing NewCachedThing(string name)
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        return new TestCachedThing { Id = Guid.NewGuid(), CreatedAt = now, UpdatedAt = now, Name = name };
    }
}
