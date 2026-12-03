using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Nordstein.Core.Common.Actors;
using Nordstein.Core.Domain;
using Nordstein.Core.Domain.Exceptions;
using Nordstein.Core.Testing;
using Nordstein.Core.Testing.Time;

namespace Nordstein.Core.Storage.Tests;

/// <summary>
/// What the repositories stamp on a row and nobody else can: the row version, which is the
/// optimistic-concurrency token, and who created and last changed the row (ADR 0009).
/// </summary>
[TestClass]
public sealed class EntityStampTests : BaseTest<Module>
{
    private static readonly Actor Alice = new(new Guid("0193e1a0-0000-7000-8000-00000000a11c"), ActorKind.User);
    private static readonly Actor Importer = new(new Guid("0193e1a0-0000-7000-8000-0000000000b0"), ActorKind.Service);

    [TestMethod]
    public async Task AddAsync_WithNoActorNamed_StoresVersionOneWrittenByTheSystemActor()
    {
        IServiceProvider services = GetServices();
        IRepository<ITestThing> repository = Things(services);

        ITestThing added = await repository.AddAsync(NewThing("first"), CancellationToken);

        added.RowVersion.Should().Be(1);
        added.CreatedBy.Should().Be(Actor.System.Id);
        added.UpdatedBy.Should().Be(Actor.System.Id);
        (await repository.GetAsync(added.Id, CancellationToken)).Should().BeEquivalentTo(added);
    }

    [TestMethod]
    public async Task AddAsync_UnderAnActor_StampsThatActorAsCreatorAndLastWriter()
    {
        IServiceProvider services = GetServices();
        services.GetRequiredService<SwitchableActorContext>().Current = Alice;

        ITestThing added = await Things(services).AddAsync(NewThing("hers"), CancellationToken);

        added.CreatedBy.Should().Be(Alice.Id);
        added.UpdatedBy.Should().Be(Alice.Id);
    }

    [TestMethod]
    public async Task AddAsync_WithStampsSetByTheCaller_OverwritesThem()
    {
        IServiceProvider services = GetServices();
        var forged = (TestThing)NewThing("forged") with { RowVersion = 99, CreatedBy = Alice.Id, UpdatedBy = Alice.Id };

        ITestThing added = await Things(services).AddAsync(forged, CancellationToken);

        added.RowVersion.Should().Be(1);
        added.CreatedBy.Should().Be(Actor.System.Id);
        added.UpdatedBy.Should().Be(Actor.System.Id);
    }

    [TestMethod]
    public async Task AddRangeAsync_StampsEveryRow()
    {
        IServiceProvider services = GetServices();
        services.GetRequiredService<SwitchableActorContext>().Current = Importer;
        IRepository<ITestThing> repository = Things(services);

        await repository.AddRangeAsync([NewThing("a"), NewThing("b"), NewThing("c")], CancellationToken);

        IReadOnlyList<ITestThing> stored = await repository.GetAllAsync(CancellationToken);
        stored.Should().HaveCount(3);
        stored.Should().AllSatisfy(thing =>
        {
            thing.RowVersion.Should().Be(1);
            thing.CreatedBy.Should().Be(Importer.Id);
            thing.UpdatedBy.Should().Be(Importer.Id);
        });
    }

    [TestMethod]
    public async Task UpdateAsync_UnderAnotherActor_RaisesTheVersionAndNamesTheWriterAndKeepsTheCreator()
    {
        IServiceProvider services = GetServices();
        SwitchableActorContext actors = services.GetRequiredService<SwitchableActorContext>();
        IRepository<ITestThing> repository = Things(services);
        actors.Current = Importer;
        ITestThing added = await repository.AddAsync(NewThing("v1"), CancellationToken);

        // The same repository instance: the actor is read on each write, never kept.
        actors.Current = Alice;
        ITestThing updated = await repository.UpdateAsync((TestThing)added with { Name = "v2" }, CancellationToken);

        updated.RowVersion.Should().Be(2);
        updated.UpdatedBy.Should().Be(Alice.Id);
        updated.CreatedBy.Should().Be(Importer.Id);
        (await repository.GetAsync(added.Id, CancellationToken)).Should().BeEquivalentTo(updated);
    }

    [TestMethod]
    public async Task UpdateAsync_WithAuthorshipChangedByTheCaller_KeepsTheStoredCreator()
    {
        IServiceProvider services = GetServices();
        IRepository<ITestThing> repository = Things(services);
        ITestThing added = await repository.AddAsync(NewThing("v1"), CancellationToken);
        var forged = (TestThing)added with { Name = "v2", CreatedBy = Alice.Id, UpdatedBy = Alice.Id };

        ITestThing updated = await repository.UpdateAsync(forged, CancellationToken);

        updated.CreatedBy.Should().Be(Actor.System.Id);
        updated.UpdatedBy.Should().Be(Actor.System.Id);
    }

    [TestMethod]
    public async Task UpdateAsync_OfSuccessiveVersions_CountsEveryWrite()
    {
        IServiceProvider services = GetServices();
        IRepository<ITestThing> repository = Things(services);
        ITestThing current = await repository.AddAsync(NewThing("v1"), CancellationToken);

        for (int write = 2; write <= 5; write++)
        {
            current = await repository.UpdateAsync((TestThing)current with { Name = "v" + write }, CancellationToken);
            current.RowVersion.Should().Be(write);
        }
    }

    [TestMethod]
    public async Task UpdateAsync_UnderAClockThatStandsStill_StillRefusesTheStaleWriter()
    {
        // Regression for the token UpdatedAt was: two versions written at one instant carried the
        // same token, so the second writer overwrote the first unnoticed.
        IServiceProvider services = GetServices();
        ManualClock clock = services.GetRequiredService<ManualClock>();
        IRepository<ITestThing> repository = Things(services);
        DateTimeOffset instant = clock.UtcNow;
        ITestThing read = await repository.AddAsync(
            new TestThing { Id = Guid.NewGuid(), CreatedAt = instant, UpdatedAt = instant, Name = "v1" }, CancellationToken);

        ITestThing first = await repository.UpdateAsync((TestThing)read with { Name = "first writer" }, CancellationToken);
        first.UpdatedAt.Should().Be(read.UpdatedAt, "the clock did not move between the two versions");

        await FluentActions
            .Invoking(() => repository.UpdateAsync((TestThing)read with { Name = "second writer" }, CancellationToken))
            .Should().ThrowAsync<OptimisticConcurrencyException>();
        (await repository.GetAsync(read.Id, CancellationToken)).Name.Should().Be("first writer");
    }

    [TestMethod]
    public async Task UpdateAsync_WithAnInstanceThatWasNeverStored_IsRefused()
    {
        // The instance handed to AddAsync keeps version 0; the stored row is the instance AddAsync returns.
        IServiceProvider services = GetServices();
        IRepository<ITestThing> repository = Things(services);
        ITestThing unsaved = NewThing("v1");
        await repository.AddAsync(unsaved, CancellationToken);

        await FluentActions
            .Invoking(() => repository.UpdateAsync((TestThing)unsaved with { Name = "v2" }, CancellationToken))
            .Should().ThrowAsync<OptimisticConcurrencyException>();
    }

    [TestMethod]
    public async Task UpdateAsync_WithAVersionAheadOfTheRow_IsRefused()
    {
        IServiceProvider services = GetServices();
        IRepository<ITestThing> repository = Things(services);
        ITestThing added = await repository.AddAsync(NewThing("v1"), CancellationToken);

        await FluentActions
            .Invoking(() => repository.UpdateAsync((TestThing)added with { RowVersion = 2 }, CancellationToken))
            .Should().ThrowAsync<OptimisticConcurrencyException>();
    }

    [TestMethod]
    public async Task UpdateAsync_OfARowAtTheLastVersion_ThrowsOverflowAndLeavesTheRow()
    {
        IServiceProvider services = GetServices();
        var id = Guid.NewGuid();
        DateTimeOffset now = services.GetRequiredService<ManualClock>().UtcNow;
        await using (TestDbContext context = services.GetRequiredService<TestDbContext>())
        {
            context.Add(new TestThingEntity { Id = id, CreatedAt = now, UpdatedAt = now, Name = "worn", RowVersion = long.MaxValue });
            await context.SaveChangesAsync(CancellationToken);
        }

        IRepository<ITestThing> repository = Things(services);
        ITestThing read = await repository.GetAsync(id, CancellationToken);

        await FluentActions
            .Invoking(() => repository.UpdateAsync((TestThing)read with { Name = "once more" }, CancellationToken))
            .Should().ThrowAsync<OverflowException>();
        ITestThing reloaded = await repository.GetAsync(id, CancellationToken);
        reloaded.Name.Should().Be("worn");
        reloaded.RowVersion.Should().Be(long.MaxValue);
    }

    [TestMethod]
    public async Task UpsertAsync_StampsAnInsertAsVersionOneAndAnUpdateAsTheNextVersion()
    {
        IServiceProvider services = GetServices();
        SwitchableActorContext actors = services.GetRequiredService<SwitchableActorContext>();
        IRepository<ITestThing> repository = Things(services);
        actors.Current = Importer;

        ITestThing inserted = await repository.UpsertAsync(NewThing("v1"), CancellationToken);
        actors.Current = Alice;
        ITestThing updated = await repository.UpsertAsync((TestThing)inserted with { Name = "v2" }, CancellationToken);

        inserted.RowVersion.Should().Be(1);
        inserted.CreatedBy.Should().Be(Importer.Id);
        updated.RowVersion.Should().Be(2);
        updated.CreatedBy.Should().Be(Importer.Id);
        updated.UpdatedBy.Should().Be(Alice.Id);
    }

    [TestMethod]
    public async Task ArchiveAsync_OfALiveRow_RaisesTheVersionAndNamesTheWriter()
    {
        IServiceProvider services = GetServices();
        SwitchableActorContext actors = services.GetRequiredService<SwitchableActorContext>();
        var repository = services.GetRequiredService<ITestDocRepository>();
        actors.Current = Importer;
        ITestDoc doc = await repository.AddAsync(NewDoc("kept"), CancellationToken);

        actors.Current = Alice;
        (await repository.ArchiveAsync(doc.Id, CancellationToken)).Should().BeTrue();

        ITestDoc archived = await repository.GetAsync(doc.Id, CancellationToken);
        archived.RowVersion.Should().Be(2);
        archived.UpdatedBy.Should().Be(Alice.Id);
        archived.CreatedBy.Should().Be(Importer.Id);
    }

    [TestMethod]
    public async Task UpdateAsync_WithAVersionReadBeforeAnArchive_IsRefused()
    {
        IServiceProvider services = GetServices();
        var repository = services.GetRequiredService<ITestDocRepository>();
        ITestDoc read = await repository.AddAsync(NewDoc("kept"), CancellationToken);
        await repository.ArchiveAsync(read.Id, CancellationToken);

        await FluentActions
            .Invoking(() => repository.UpdateAsync((TestDoc)read with { Title = "edited after the archive" }, CancellationToken))
            .Should().ThrowAsync<OptimisticConcurrencyException>();
    }

    [TestMethod]
    public async Task ArchiveAsync_WithNothingToArchive_WritesNothing()
    {
        IServiceProvider services = GetServices();
        var repository = services.GetRequiredService<ITestDocRepository>();
        ITestDoc doc = await repository.AddAsync(NewDoc("kept"), CancellationToken);
        await repository.ArchiveAsync(doc.Id, CancellationToken);

        services.GetRequiredService<SwitchableActorContext>().Current = Alice;
        (await repository.ArchiveAsync(doc.Id, CancellationToken)).Should().BeFalse();

        ITestDoc reloaded = await repository.GetAsync(doc.Id, CancellationToken);
        reloaded.RowVersion.Should().Be(2);
        reloaded.UpdatedBy.Should().Be(Actor.System.Id);
    }

    [TestMethod]
    public async Task Unarchive_OfAnArchivedRow_RaisesTheVersionAndNamesTheWriter()
    {
        IServiceProvider services = GetServices();
        SwitchableActorContext actors = services.GetRequiredService<SwitchableActorContext>();
        var repository = services.GetRequiredService<ITestDocRepository>();
        actors.Current = Importer;
        ITestDoc doc = await repository.AddAsync(NewDoc("back"), CancellationToken);
        await repository.ArchiveAsync(doc.Id, CancellationToken);

        actors.Current = Alice;
        await repository.Unarchive(doc.Id, CancellationToken);

        ITestDoc live = await repository.GetAsync(doc.Id, CancellationToken);
        live.IsArchived.Should().BeFalse();
        live.RowVersion.Should().Be(3);
        live.UpdatedBy.Should().Be(Alice.Id);
        live.CreatedBy.Should().Be(Importer.Id);
    }

    [TestMethod]
    public void Model_ThatIgnoresTheRowVersion_IsRefused()
    {
        DbContextOptions<VersionlessContext> options = new DbContextOptionsBuilder<VersionlessContext>()
            .UseInMemoryDatabase("core-storage-versionless-" + Guid.NewGuid())
            .ConfigureWarnings(warnings => warnings.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        using var context = new VersionlessContext([new VersionlessConfiguration()], options);

        Action act = () => _ = context.Model;

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("The model of TestThingEntity does not map RowVersion.*");
    }

    [TestMethod]
    public void Model_WithAKeylessEntityThatLeavesTheRowVersionOut_IsBuiltWithoutAToken()
    {
        DbContextOptions<ReadOnlyContext> options = new DbContextOptionsBuilder<ReadOnlyContext>()
            .UseInMemoryDatabase("core-storage-read-only-" + Guid.NewGuid())
            .Options;
        using var context = new ReadOnlyContext([new KeylessConfiguration()], options);

        var entityType = context.Model.FindEntityType(typeof(TestThingEntity));

        entityType.Should().NotBeNull();
        entityType.GetProperties().Should().NotContain(property => property.IsConcurrencyToken);
    }

    private static IRepository<ITestThing> Things(IServiceProvider services)
        => services.GetRequiredService<IRepository<ITestThing>>();

    private static ITestThing NewThing(string name)
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        return new TestThing { Id = Guid.NewGuid(), CreatedAt = now, UpdatedAt = now, Name = name };
    }

    private static ITestDoc NewDoc(string title)
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        return new TestDoc { Id = Guid.NewGuid(), CreatedAt = now, UpdatedAt = now, IsArchived = false, Title = title };
    }

    // A context of its own type: EF Core caches one model per context type, and this model must be built here.
    private sealed class VersionlessContext : NordsteinDbContext
    {
        public VersionlessContext(IEnumerable<IModelConfiguration> configurations, DbContextOptions<VersionlessContext> options)
            : base(configurations, options)
        {
        }
    }

    private sealed class ReadOnlyContext : NordsteinDbContext
    {
        public ReadOnlyContext(IEnumerable<IModelConfiguration> configurations, DbContextOptions<ReadOnlyContext> options)
            : base(configurations, options)
        {
        }
    }

    // A read model over the entity's shape, as a view would be mapped: never written.
    private sealed class KeylessConfiguration : IModelConfiguration
    {
        public void CreateModel(ModelBuilder builder)
            => builder.Entity<TestThingEntity>(entity =>
            {
                entity.HasNoKey();
                entity.Ignore(thing => thing.RowVersion);
            });
    }

    // Not an AbstractEntityConfiguration, so discovery never takes it for the entity's configuration.
    private sealed class VersionlessConfiguration : IModelConfiguration
    {
        public void CreateModel(ModelBuilder builder)
            => builder.Entity<TestThingEntity>(entity =>
            {
                entity.HasKey(thing => thing.Id);
                entity.Ignore(thing => thing.RowVersion);
            });
    }
}
