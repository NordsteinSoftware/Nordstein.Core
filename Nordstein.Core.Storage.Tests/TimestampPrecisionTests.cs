using Autofac;
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Nordstein.Core.Domain;
using Nordstein.Core.Testing;
using Nordstein.Core.Testing.Time;

namespace Nordstein.Core.Storage.Tests;

/// <summary>
/// A save stores every <see cref="DateTimeOffset"/> at the precision of the database, one
/// microsecond, and the saved instance carries the stored value (ADR 0012). .NET counts in steps
/// of 100 nanoseconds: without this, what a repository returns after a write differs from what
/// it reads back on PostgreSQL. The in-memory provider would keep every tick, so the context
/// does it on every provider.
/// </summary>
[TestClass]
public sealed class TimestampPrecisionTests : BaseTest<Module>
{
    // Seven steps of 100 ns past a whole microsecond: an instant no timestamptz can hold.
    private static DateTimeOffset FinerThanAMicrosecond
        => new DateTimeOffset(2026, 3, 4, 5, 6, 7, TimeSpan.Zero).AddTicks(1_234_567);

    private static DateTimeOffset ToTheMicrosecond
        => new DateTimeOffset(2026, 3, 4, 5, 6, 7, TimeSpan.Zero).AddTicks(1_234_560);

    [TestMethod]
    public async Task AddAsync_TimestampsFinerThanAMicrosecond_ReturnsAndStoresThemToTheMicrosecond()
    {
        IServiceProvider services = GetServices();
        var repository = services.GetRequiredService<IRepository<ITestThing>>();
        var thing = new TestThing { Id = Guid.NewGuid(), CreatedAt = FinerThanAMicrosecond, UpdatedAt = FinerThanAMicrosecond, Name = "fine" };

        ITestThing added = await repository.AddAsync(thing, CancellationToken);
        ITestThing read = await repository.GetAsync(thing.Id, CancellationToken);

        added.CreatedAt.Should().Be(ToTheMicrosecond);
        added.UpdatedAt.Should().Be(ToTheMicrosecond);
        read.CreatedAt.Should().Be(added.CreatedAt);
        read.UpdatedAt.Should().Be(added.UpdatedAt);
    }

    [TestMethod]
    public async Task UpdateAsync_ClockFinerThanAMicrosecond_ReturnsAndStoresUpdatedAtToTheMicrosecond()
    {
        IServiceProvider services = GetServices();
        var repository = services.GetRequiredService<IRepository<ITestThing>>();
        var clock = services.GetRequiredService<ManualClock>();
        DateTimeOffset created = ToTheMicrosecond.AddDays(-1);
        ITestThing added = await repository.AddAsync(
            new TestThing { Id = Guid.NewGuid(), CreatedAt = created, UpdatedAt = created, Name = "before" },
            CancellationToken);
        clock.SetUtcNow(FinerThanAMicrosecond);

        ITestThing updated = await repository.UpdateAsync((TestThing)added with { Name = "after" }, CancellationToken);
        ITestThing read = await repository.GetAsync(added.Id, CancellationToken);

        updated.UpdatedAt.Should().Be(ToTheMicrosecond);
        read.UpdatedAt.Should().Be(updated.UpdatedAt);
    }

    [TestMethod]
    public async Task AddRangeAsync_TimestampsFinerThanAMicrosecond_StoresThemToTheMicrosecond()
    {
        IServiceProvider services = GetServices();
        var repository = services.GetRequiredService<IRepository<ITestThing>>();
        var thing = new TestThing { Id = Guid.NewGuid(), CreatedAt = FinerThanAMicrosecond, UpdatedAt = FinerThanAMicrosecond, Name = "bulk" };

        await repository.AddRangeAsync([thing], CancellationToken);

        (await repository.GetAsync(thing.Id, CancellationToken)).CreatedAt.Should().Be(ToTheMicrosecond);
    }

    [TestMethod]
    public async Task SaveChangesAsync_OptionalTimestamp_IsStoredToTheMicrosecondOrLeftEmpty()
    {
        using IContainer container = Stamped();
        StampedDbContext context = container.Resolve<StampedDbContext>();
        var ended = new StampedRow { Id = 1, At = ToTheMicrosecond, EndedAt = FinerThanAMicrosecond, Exact = ToTheMicrosecond };
        var open = new StampedRow { Id = 2, At = ToTheMicrosecond, EndedAt = null, Exact = ToTheMicrosecond };
        context.AddRange(ended, open);

        await context.SaveChangesAsync(CancellationToken);

        ended.EndedAt.Should().Be(ToTheMicrosecond);
        open.EndedAt.Should().BeNull();
    }

    [TestMethod]
    public void SaveChanges_TimestampFinerThanAMicrosecond_IsStoredToTheMicrosecond()
    {
        using IContainer container = Stamped();
        StampedDbContext context = container.Resolve<StampedDbContext>();
        var row = new StampedRow { Id = 1, At = FinerThanAMicrosecond, Exact = ToTheMicrosecond };
        context.Add(row);

        context.SaveChanges();

        row.At.Should().Be(ToTheMicrosecond);
    }

    [TestMethod]
    public async Task SaveChangesAsync_TimestampWithAnOffset_KeepsTheOffset()
    {
        using IContainer container = Stamped();
        StampedDbContext context = container.Resolve<StampedDbContext>();
        var offset = TimeSpan.FromHours(2);
        var row = new StampedRow { Id = 1, At = FinerThanAMicrosecond.ToOffset(offset), Exact = ToTheMicrosecond };
        context.Add(row);

        await context.SaveChangesAsync(CancellationToken);

        row.At.Should().Be(ToTheMicrosecond);
        row.At.Offset.Should().Be(offset, "only the precision is the database's; which offsets it takes is the provider's rule");
    }

    [TestMethod]
    public async Task SaveChangesAsync_TimestampOfAnOwnedType_IsStoredToTheMicrosecond()
    {
        using IContainer container = Stamped();
        StampedDbContext context = container.Resolve<StampedDbContext>();
        var row = new StampedRow
        {
            Id = 1,
            At = ToTheMicrosecond,
            Exact = ToTheMicrosecond,
            Period = new StampedPeriod { From = FinerThanAMicrosecond },
        };
        context.Add(row);

        await context.SaveChangesAsync(CancellationToken);

        row.Period.From.Should().Be(ToTheMicrosecond);
    }

    [TestMethod]
    public async Task SaveChangesAsync_TimestampThatIsTheKeyOfANewRow_IsStoredToTheMicrosecond()
    {
        using IContainer container = Stamped();
        StampedDbContext context = container.Resolve<StampedDbContext>();
        var reading = new TimedReading { At = FinerThanAMicrosecond, Value = 7 };
        context.Add(reading);

        await context.SaveChangesAsync(CancellationToken);

        reading.At.Should().Be(ToTheMicrosecond);
        (await context.Set<TimedReading>().SingleAsync(CancellationToken)).At.Should().Be(ToTheMicrosecond);
    }

    [TestMethod]
    public async Task SaveChangesAsync_TimestampWithAConversionOfItsOwn_IsLeftAsItIs()
    {
        // A model that converts a timestamp itself (to a number, to text) chose how it is stored;
        // the conversion keeps what it keeps.
        using IContainer container = Stamped();
        StampedDbContext context = container.Resolve<StampedDbContext>();
        var row = new StampedRow { Id = 1, At = ToTheMicrosecond, Exact = FinerThanAMicrosecond };
        context.Add(row);

        await context.SaveChangesAsync(CancellationToken);

        row.Exact.Should().Be(FinerThanAMicrosecond);
    }

    [TestMethod]
    public async Task SaveChangesAsync_ChangedTimestampOfAStoredRow_IsStoredToTheMicrosecond()
    {
        using IContainer container = Stamped();
        StampedDbContext context = container.Resolve<StampedDbContext>();
        var changed = new StampedRow { Id = 1, At = ToTheMicrosecond.AddDays(-1), Exact = ToTheMicrosecond };
        var untouched = new StampedRow { Id = 2, At = ToTheMicrosecond.AddDays(-1), Exact = ToTheMicrosecond };
        context.AddRange(changed, untouched);
        await context.SaveChangesAsync(CancellationToken);

        context.Entry(changed).Property(row => row.At).CurrentValue = FinerThanAMicrosecond;
        await context.SaveChangesAsync(CancellationToken);

        changed.At.Should().Be(ToTheMicrosecond);
        untouched.At.Should().Be(ToTheMicrosecond.AddDays(-1));
        context.Entry(untouched).State.Should().Be(EntityState.Unchanged);
    }

    [TestMethod]
    public async Task SaveChangesAsync_AutomaticChangeDetectionSwitchedOff_StillStoresAnAddedRowToTheMicrosecond()
    {
        using IContainer container = Stamped();
        StampedDbContext context = container.Resolve<StampedDbContext>();
        context.ChangeTracker.AutoDetectChangesEnabled = false;
        var row = new StampedRow { Id = 1, At = FinerThanAMicrosecond, Exact = ToTheMicrosecond };
        context.Add(row);

        await context.SaveChangesAsync(CancellationToken);

        row.At.Should().Be(ToTheMicrosecond);
    }

    [TestMethod]
    public async Task SaveChangesAsync_PartialUpdateOfAnAttachedRow_WritesNoTimestampTheCallerDidNotChange()
    {
        // The caller attaches an instance it did not read in this unit and changes one property.
        // Its other timestamps are not part of the write, however fine they are: aligning them
        // would send them, and overwrite what the row holds.
        using IContainer container = Stamped();
        DateTimeOffset stored = ToTheMicrosecond.AddDays(-1);
        await using (ILifetimeScope first = container.BeginLifetimeScope())
        {
            StampedDbContext context = first.Resolve<StampedDbContext>();
            context.Add(new StampedRow { Id = 1, At = stored, Exact = ToTheMicrosecond });
            await context.SaveChangesAsync(CancellationToken);
        }

        var stale = new StampedRow { Id = 1, At = FinerThanAMicrosecond, Exact = ToTheMicrosecond };
        await using (ILifetimeScope second = container.BeginLifetimeScope())
        {
            StampedDbContext context = second.Resolve<StampedDbContext>();
            context.Attach(stale);
            context.Entry(stale).Property(row => row.EndedAt).CurrentValue = FinerThanAMicrosecond;
            await context.SaveChangesAsync(CancellationToken);
        }

        await using ILifetimeScope third = container.BeginLifetimeScope();
        StampedRow read = await third.Resolve<StampedDbContext>().Set<StampedRow>().SingleAsync(CancellationToken);
        read.At.Should().Be(stored, "the caller did not change it");
        read.EndedAt.Should().Be(ToTheMicrosecond, "the caller changed it");
        stale.At.Should().Be(FinerThanAMicrosecond, "a value that is not written is not touched");
    }

    [TestMethod]
    public async Task SaveChangesAsync_UpdateOfARowWhoseTimestampKeyIsFinerThanStored_LeavesTheKeyAsItIs()
    {
        // The key of a row that is not new is never part of a write, and EF Core refuses to change
        // it. The provider decides whether the finer key finds the row; in memory it does not.
        using IContainer container = Stamped();
        await using (ILifetimeScope first = container.BeginLifetimeScope())
        {
            StampedDbContext context = first.Resolve<StampedDbContext>();
            context.Add(new TimedReading { At = ToTheMicrosecond, Value = 7 });
            await context.SaveChangesAsync(CancellationToken);
        }

        await using ILifetimeScope second = container.BeginLifetimeScope();
        StampedDbContext other = second.Resolve<StampedDbContext>();
        var finer = new TimedReading { At = FinerThanAMicrosecond, Value = 8 };
        other.Update(finer);

        Func<Task> act = () => other.SaveChangesAsync(CancellationToken);

        await act.Should().ThrowAsync<DbUpdateConcurrencyException>();
        finer.At.Should().Be(FinerThanAMicrosecond);
    }

    private static IContainer Stamped()
    {
        var builder = new ContainerBuilder();
        builder.RegisterModule(new StorageFoundationModule<StampedDbContext>());
        builder.RegisterType<StampedRowModel>().As<IModelConfiguration>();
        builder.RegisterInstance(new DbContextOptionsBuilder<StampedDbContext>()
            .UseInMemoryDatabase("core-storage-precision-" + Guid.NewGuid())
            .Options);
        return builder.Build();
    }

    /// <summary>A row with a required and an optional timestamp, and one the model converts itself.</summary>
    private sealed class StampedRow
    {
        public int Id { get; init; }

        public DateTimeOffset At { get; init; }

        public DateTimeOffset? EndedAt { get; init; }

        public DateTimeOffset Exact { get; init; }

        public StampedPeriod? Period { get; init; }
    }

    /// <summary>A value the row owns.</summary>
    private sealed class StampedPeriod
    {
        public DateTimeOffset From { get; init; }
    }

    /// <summary>A row whose key is its instant.</summary>
    private sealed class TimedReading
    {
        public DateTimeOffset At { get; init; }

        public int Value { get; init; }
    }

    private sealed class StampedRowModel : IModelConfiguration
    {
        public void CreateModel(ModelBuilder builder)
            => builder.Entity<StampedRow>(row =>
            {
                row.ToTable("StampedRows");
                row.HasKey(stamped => stamped.Id);
                row.Property(stamped => stamped.Id).ValueGeneratedNever();
                row.Property(stamped => stamped.Exact).HasConversion<long>();
                row.OwnsOne(stamped => stamped.Period);
            })
            .Entity<TimedReading>(reading =>
            {
                reading.ToTable("TimedReadings");
                reading.HasKey(timed => timed.At);
            });
    }

    private sealed class StampedDbContext : NordsteinDbContext
    {
        public StampedDbContext(IEnumerable<IModelConfiguration> configurations, DbContextOptions<StampedDbContext> options)
            : base(configurations, options)
        {
        }
    }
}
