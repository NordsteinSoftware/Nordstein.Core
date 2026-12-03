using Autofac;
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Nordstein.Core.Domain;
using Nordstein.Core.Domain.Exceptions;
using Nordstein.Core.Testing;
using Nordstein.Core.Testing.Postgres;

namespace Nordstein.Core.Storage.Tests.Postgres;

/// <summary>
/// The generic repositories on a real PostgreSQL: what the in-memory provider cannot show. It
/// enforces no key, no unique index and no concurrency token in the database, and it keeps a
/// timestamp at a precision PostgreSQL does not have.
/// </summary>
[TestClass]
[TestCategory("Integration")]
public sealed class PostgresRepositoryTests : BaseTest<Module>
{
    [TestMethod]
    public async Task AddAsync_ThenGetAsync_ReturnsWhatAddAsyncReturned()
    {
        await using PostgresDatabase database = await SharedPostgres.CreateDatabaseAsync(CancellationToken);
        var repository = ServicesOn(database).GetRequiredService<IRepository<ITestThing>>();

        ITestThing added = await repository.AddAsync(NewThing("stored"), CancellationToken);
        ITestThing read = await repository.GetAsync(added.Id, CancellationToken);

        read.Should().BeEquivalentTo(added, "the caller continues with what AddAsync returned");
        read.RowVersion.Should().Be(1);
    }

    [TestMethod]
    public async Task UpdateAsync_ThenGetAsync_ReturnsWhatUpdateAsyncReturned()
    {
        await using PostgresDatabase database = await SharedPostgres.CreateDatabaseAsync(CancellationToken);
        var repository = ServicesOn(database).GetRequiredService<IRepository<ITestThing>>();
        ITestThing added = await repository.AddAsync(NewThing("first"), CancellationToken);

        ITestThing updated = await repository.UpdateAsync((TestThing)added with { Name = "second" }, CancellationToken);
        ITestThing read = await repository.GetAsync(added.Id, CancellationToken);

        read.Should().BeEquivalentTo(updated);
        read.RowVersion.Should().Be(2);
        read.Name.Should().Be("second");
    }

    [TestMethod]
    public async Task AddAsync_SameIdFromManyWritersAtOnce_StoresOneAndRefusesTheOthers()
    {
        await using PostgresDatabase database = await SharedPostgres.CreateDatabaseAsync(CancellationToken);
        IServiceProvider services = ServicesOn(database);
        ITestThing contested = NewThing("contested");
        using var start = new SemaphoreSlim(0);
        const int writers = 12;

        Task<Exception?>[] attempts = [.. Enumerable.Range(0, writers).Select(_ => Task.Run(
            async () =>
            {
                await start.WaitAsync(CancellationToken);
                using IServiceScope work = services.CreateScope();
                try
                {
                    await work.ServiceProvider.GetRequiredService<IRepository<ITestThing>>().AddAsync(contested, CancellationToken);
                    return null;
                }
                catch (EntityAlreadyExistsException refused)
                {
                    return (Exception?)refused;
                }
            },
            CancellationToken))];
        start.Release(writers);
        Exception?[] outcomes = await Task.WhenAll(attempts);

        outcomes.Count(outcome => outcome is null).Should().Be(1, "the key admits one row");
        outcomes.Count(outcome => outcome is EntityAlreadyExistsException).Should().Be(writers - 1);
        (await services.GetRequiredService<IRepository<ITestThing>>().CountAsync(CancellationToken)).Should().Be(1);
    }

    [TestMethod]
    public async Task SaveChangesAsync_KeyTakenAfterThePreCheck_ThrowsEntityAlreadyExistsAndTheNextUnitOfWorkGoesOn()
    {
        // The writer that lost the race is past the repository's look for the id: only the
        // database refuses it. The unit of work ends with the exception; the next one is unharmed.
        await using PostgresDatabase database = await SharedPostgres.CreateDatabaseAsync(CancellationToken);
        IServiceProvider services = ServicesOn(database);
        var repository = services.GetRequiredService<IRepository<ITestThing>>();
        ITestThing first = await repository.AddAsync(NewThing("first"), CancellationToken);
        var transaction = services.GetRequiredService<ITransaction>();
        var ambient = services.GetRequiredService<AmbientDbContext>();

        Func<Task> act = () => transaction.InvokeAsync(async () =>
        {
            DbContext context = ambient.RequireContext();
            context.Add(new TestThingEntity
            {
                Id = first.Id,
                CreatedAt = first.CreatedAt,
                UpdatedAt = first.UpdatedAt,
                RowVersion = 1,
                Name = "second writer",
            });
            await context.SaveChangesAsync(CancellationToken);
        }, CancellationToken);

        (await act.Should().ThrowAsync<EntityAlreadyExistsException>()).WithMessage("*'ITestThing'*");
        (await repository.GetAsync(first.Id, CancellationToken)).Name.Should().Be("first");
        (await repository.AddAsync(NewThing("after the refusal"), CancellationToken)).RowVersion.Should().Be(1);
    }

    [TestMethod]
    public async Task UpdateAsync_OfAVersionAnotherWriterAlreadyReplaced_ThrowsOptimisticConcurrency()
    {
        await using PostgresDatabase database = await SharedPostgres.CreateDatabaseAsync(CancellationToken);
        var repository = ServicesOn(database).GetRequiredService<IRepository<ITestThing>>();
        ITestThing read = await repository.AddAsync(NewThing("read by two"), CancellationToken);
        await repository.UpdateAsync((TestThing)read with { Name = "first writer" }, CancellationToken);

        Func<Task> act = () => repository.UpdateAsync((TestThing)read with { Name = "second writer" }, CancellationToken);

        await act.Should().ThrowAsync<OptimisticConcurrencyException>();
        (await repository.GetAsync(read.Id, CancellationToken)).Name.Should().Be("first writer");
    }

    [TestMethod]
    public async Task SaveChangesAsync_OfARowWhoseVersionMovedAfterItWasRead_IsRefusedByTheDatabase()
    {
        // The token in the database, without the repository's check in memory before it: the
        // UPDATE names the version it read and finds no row.
        await using PostgresDatabase database = await SharedPostgres.CreateDatabaseAsync(CancellationToken);
        IServiceProvider services = ServicesOn(database);
        ITestThing stored = await services.GetRequiredService<IRepository<ITestThing>>()
            .AddAsync(NewThing("moved on"), CancellationToken);
        await using TestDbContext reader = services.GetRequiredService<TestDbContext>();
        TestThingEntity read = await reader.Set<TestThingEntity>().SingleAsync(thing => thing.Id == stored.Id, CancellationToken);
        await using (TestDbContext other = services.GetRequiredService<TestDbContext>())
        {
            await other.Set<TestThingEntity>()
                .Where(thing => thing.Id == stored.Id)
                .ExecuteUpdateAsync(set => set.SetProperty(thing => thing.RowVersion, thing => thing.RowVersion + 1), CancellationToken);
        }

        reader.Entry(read).CurrentValues.SetValues(read with { Name = "stale write", RowVersion = read.RowVersion + 1 });
        Func<Task> act = () => reader.SaveChangesAsync(CancellationToken);

        await act.Should().ThrowAsync<DbUpdateConcurrencyException>();
    }

    [TestMethod]
    public async Task GetAllAsync_OfRowsAddedOneAfterAnother_CanBeOrderedByTheirTimeOrderedIds()
    {
        await using PostgresDatabase database = await SharedPostgres.CreateDatabaseAsync(CancellationToken);
        IServiceProvider services = ServicesOn(database);
        var repository = services.GetRequiredService<IRepository<ITestThing>>();
        DateTimeOffset start = DateTimeOffset.UtcNow;
        Guid[] added =
        [
            (await repository.AddAsync(NewThing("a", Guid.CreateVersion7(start)), CancellationToken)).Id,
            (await repository.AddAsync(NewThing("b", Guid.CreateVersion7(start.AddMilliseconds(5))), CancellationToken)).Id,
            (await repository.AddAsync(NewThing("c", Guid.CreateVersion7(start.AddMilliseconds(10))), CancellationToken)).Id,
        ];

        await using TestDbContext context = services.GetRequiredService<TestDbContext>();
        Guid[] ordered = await context.Set<TestThingEntity>().OrderBy(thing => thing.Id).Select(thing => thing.Id).ToArrayAsync(CancellationToken);

        ordered.Should().Equal(added, "PostgreSQL orders uuid values as the bytes of their text form, time first");
    }

    private IServiceProvider ServicesOn(PostgresDatabase database)
        => GetServices(builder => builder.RegisterInstance(
            new DbContextOptionsBuilder<TestDbContext>().UseNpgsql(database.ConnectionString).Options));

    private static TestThing NewThing(string name, Guid? id = null)
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        return new TestThing { Id = id ?? Guid.NewGuid(), CreatedAt = now, UpdatedAt = now, Name = name };
    }
}
