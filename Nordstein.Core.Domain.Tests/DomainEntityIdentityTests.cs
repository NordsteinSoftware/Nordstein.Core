using System.Buffers.Binary;
using System.ComponentModel.DataAnnotations;
using Autofac;
using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Nordstein.Core.Common.Time;
using Nordstein.Core.Testing;
using Nordstein.Core.Testing.Time;

namespace Nordstein.Core.Domain.Tests;

/// <summary>
/// What the entity base says about a row's identity beyond its timestamps: the time-ordered id of
/// a new entity, and the row version and authorship a new entity starts with and an existing one
/// carries from its stored data.
/// </summary>
[TestClass]
public sealed class DomainEntityIdentityTests : BaseTest<Module>
{
    private static readonly DateTimeOffset Pinned = new(2031, 3, 4, 5, 6, 7, 891, TimeSpan.Zero);

    [TestMethod]
    public void Constructor_ForNewEntity_AssignsAVersion7IdWithTheClocksTime()
    {
        TestEntity entity = NewEntityAt(Pinned);

        entity.Id.Version.Should().Be(7);
        UnixMillisecondsOf(entity.Id).Should().Be(Pinned.ToUnixTimeMilliseconds());
    }

    [TestMethod]
    public void Constructor_ForNewEntity_ReadsTheClockOnceForIdAndTimestamps()
    {
        var clock = new CountingClock(Pinned);
        IServiceProvider services = GetServices();

        var entity = new TestEntity(services.GetRequiredService<IRepository<ITestEntity>>(), clock);

        clock.Readings.Should().Be(1);
        entity.CreatedAt.Should().Be(Pinned);
        entity.UpdatedAt.Should().Be(Pinned);
    }

    [TestMethod]
    public void Constructor_ForNewEntitiesOfLaterMilliseconds_AssignsIdsThatSortLater()
    {
        TestEntity earlier = NewEntityAt(Pinned);
        TestEntity later = NewEntityAt(Pinned.AddMilliseconds(1));

        // The order a database gives a uuid column: bytewise, most significant first.
        later.Id.ToByteArray(bigEndian: true).AsSpan()
            .SequenceCompareTo(earlier.Id.ToByteArray(bigEndian: true)).Should().BePositive();
    }

    [TestMethod]
    public void Constructor_ForNewEntitiesOfOneMillisecond_AssignsDifferentIds()
    {
        HashSet<Guid> ids = [.. Enumerable.Range(0, 1000).Select(_ => NewEntityAt(Pinned).Id)];

        ids.Should().HaveCount(1000);
    }

    [TestMethod]
    public void Constructor_ForNewEntityUnderAClockBeforeTheUnixEpoch_AssignsAnIdAtTheEpoch()
    {
        DateTimeOffset beforeEpoch = new(1969, 12, 31, 23, 59, 59, TimeSpan.Zero);

        TestEntity entity = NewEntityAt(beforeEpoch);

        entity.Id.Version.Should().Be(7);
        UnixMillisecondsOf(entity.Id).Should().Be(0);
        entity.CreatedAt.Should().Be(beforeEpoch, "the timestamps still say what the clock said");
    }

    [TestMethod]
    public void Constructor_ForNewEntityAtTheUnixEpoch_AssignsAnIdAtTheEpoch()
    {
        TestEntity entity = NewEntityAt(DateTimeOffset.UnixEpoch);

        UnixMillisecondsOf(entity.Id).Should().Be(0);
    }

    [TestMethod]
    public void Constructor_ForNewEntityAtTheLatestInstant_AssignsAVersion7Id()
    {
        TestEntity entity = NewEntityAt(DateTimeOffset.MaxValue);

        entity.Id.Version.Should().Be(7);
        UnixMillisecondsOf(entity.Id).Should().Be(DateTimeOffset.MaxValue.ToUnixTimeMilliseconds());
    }

    [TestMethod]
    public void Constructor_ForNewEntity_StartsUnstored_WithVersionZeroAndNoAuthor()
    {
        TestEntity entity = NewEntityAt(Pinned);

        entity.RowVersion.Should().Be(0);
        entity.CreatedBy.Should().Be(Guid.Empty);
        entity.UpdatedBy.Should().Be(Guid.Empty);
    }

    [TestMethod]
    public void Constructor_ForExistingEntity_CopiesIdRowVersionAndAuthorship()
    {
        IServiceProvider services = GetServices();
        IClock clock = services.GetRequiredService<IClock>();
        DateTimeOffset past = clock.UtcNow.AddMinutes(-5);
        var creator = Guid.NewGuid();
        var editor = Guid.NewGuid();
        // An id stored before ids were time-ordered stays what it is.
        var storedId = Guid.NewGuid();
        var data = new ExistingEntityData(storedId, past, past, false)
        {
            RowVersion = 41,
            CreatedBy = creator,
            UpdatedBy = editor,
        };

        var entity = new TestEntity(data, services.GetRequiredService<IRepository<ITestEntity>>(), clock);

        entity.Id.Should().Be(storedId);
        entity.RowVersion.Should().Be(41);
        entity.CreatedBy.Should().Be(creator);
        entity.UpdatedBy.Should().Be(editor);
    }

    [TestMethod]
    public void Validate_ForANegativeRowVersion_ProducesValidationError()
    {
        IServiceProvider services = GetServices();
        IClock clock = services.GetRequiredService<IClock>();
        DateTimeOffset past = clock.UtcNow.AddMinutes(-5);
        var data = new ExistingEntityData(Guid.NewGuid(), past, past, false) { RowVersion = -1 };
        var entity = new TestEntity(data, services.GetRequiredService<IRepository<ITestEntity>>(), clock);

        var results = new List<ValidationResult>();
        bool valid = Validator.TryValidateObject(entity, new ValidationContext(entity), results, validateAllProperties: true);

        valid.Should().BeFalse();
        results.Should().ContainSingle().Which.MemberNames.Should().Equal(nameof(IDomainEntityData.RowVersion));
    }

    [TestMethod]
    [DataRow(0L)]
    [DataRow(1L)]
    [DataRow(long.MaxValue)]
    public void Validate_ForARowVersionOfZeroOrAbove_ProducesNoValidationError(long rowVersion)
    {
        IServiceProvider services = GetServices();
        IClock clock = services.GetRequiredService<IClock>();
        DateTimeOffset past = clock.UtcNow.AddMinutes(-5);
        var data = new ExistingEntityData(Guid.NewGuid(), past, past, false) { RowVersion = rowVersion };
        var entity = new TestEntity(data, services.GetRequiredService<IRepository<ITestEntity>>(), clock);

        var results = new List<ValidationResult>();
        bool valid = Validator.TryValidateObject(entity, new ValidationContext(entity), results, validateAllProperties: true);

        valid.Should().BeTrue();
        results.Should().BeEmpty();
    }

    private TestEntity NewEntityAt(DateTimeOffset now)
    {
        var clock = new ManualClock(now);
        IServiceProvider services = GetServices(builder => builder.RegisterInstance(clock).As<IClock>());
        return new TestEntity(services.GetRequiredService<IRepository<ITestEntity>>(), clock);
    }

    // The first 48 bits of a version 7 UUID, most significant byte first: milliseconds since the Unix epoch.
    private static long UnixMillisecondsOf(Guid id)
    {
        byte[] bytes = id.ToByteArray(bigEndian: true);
        return (long)(BinaryPrimitives.ReadUInt64BigEndian(bytes) >> 16);
    }

    private sealed class CountingClock : IClock
    {
        private readonly DateTimeOffset now;

        public CountingClock(DateTimeOffset now)
        {
            this.now = now;
        }

        public int Readings { get; private set; }

        public DateTimeOffset UtcNow
        {
            get
            {
                Readings++;
                return now;
            }
        }
    }
}
