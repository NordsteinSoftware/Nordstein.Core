using System.Data.Common;
using Autofac;
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Nordstein.Core.Domain;
using Nordstein.Core.Domain.Exceptions;
using Nordstein.Core.Testing;

namespace Nordstein.Core.Storage.Tests;

/// <summary>
/// A save the database refuses on a unique index or constraint leaves the context as
/// <see cref="EntityAlreadyExistsException"/> (ADR 0012). The in-memory provider enforces no
/// unique index, so an interceptor refuses the save the way a relational provider reports it:
/// a <see cref="DbUpdateException"/> around a <see cref="DbException"/> with the SQLSTATE.
/// The same paths run on a real PostgreSQL in the PostgreSQL-backed tests.
/// </summary>
[TestClass]
public sealed class UniqueViolationTests : BaseTest<Module>
{
    private const string UniqueViolation = "23505";
    private const string ForeignKeyViolation = "23503";

    [TestMethod]
    public async Task SaveChangesAsync_RefusedWithAUniqueViolation_ThrowsEntityAlreadyExistsNamingTheDomainType()
    {
        var refusal = new Refusal(context => Refused(context, UniqueViolation));
        await using TestDbContext context = ContextWith(refusal);
        context.Add(NewThingEntity());

        Func<Task> act = () => context.SaveChangesAsync(CancellationToken);

        (await act.Should().ThrowAsync<EntityAlreadyExistsException>())
            .WithMessage("Entity of type 'ITestThing' with the same unique key already exists.")
            .WithInnerException<DbUpdateException>();
    }

    [TestMethod]
    public void SaveChanges_RefusedWithAUniqueViolation_ThrowsEntityAlreadyExistsNamingTheDomainType()
    {
        var refusal = new Refusal(context => Refused(context, UniqueViolation));
        using TestDbContext context = ContextWith(refusal);
        context.Add(NewThingEntity());

        Action act = () => context.SaveChanges();

        act.Should().Throw<EntityAlreadyExistsException>()
            .WithMessage("Entity of type 'ITestThing' with the same unique key already exists.")
            .WithInnerException<DbUpdateException>();
    }

    [TestMethod]
    public async Task SaveChangesAsync_UniqueViolationOfARowWithoutADomainType_NamesTheStoredType()
    {
        var refusal = new Refusal(context => Refused(context, UniqueViolation));
        await using TestDbContext context = ContextWith(refusal, typeof(TestJoinRow));
        context.Add(new TestJoinRow { LeftId = Guid.NewGuid(), RightId = Guid.NewGuid() });

        Func<Task> act = () => context.SaveChangesAsync(CancellationToken);

        (await act.Should().ThrowAsync<EntityAlreadyExistsException>()).WithMessage("*'TestJoinRow'*");
    }

    [TestMethod]
    public async Task SaveChangesAsync_UniqueViolationThatNamesNoRow_NamesNoType()
    {
        // A provider attributes a refused statement to the rows of its batch. Should one ever
        // not, the conflict is still reported as what it is.
        var refusal = new Refusal(_ => new DbUpdateException("refused", new RefusedByTheDatabase(UniqueViolation)));
        await using TestDbContext context = ContextWith(refusal);
        context.Add(NewThingEntity());

        Func<Task> act = () => context.SaveChangesAsync(CancellationToken);

        (await act.Should().ThrowAsync<EntityAlreadyExistsException>()).WithMessage("*'Object'*");
    }

    [TestMethod]
    public async Task SaveChangesAsync_RefusedForAnotherReason_PassesTheProvidersExceptionOn()
    {
        var refusal = new Refusal(context => Refused(context, ForeignKeyViolation));
        await using TestDbContext context = ContextWith(refusal);
        context.Add(NewThingEntity());

        Func<Task> act = () => context.SaveChangesAsync(CancellationToken);

        (await act.Should().ThrowExactlyAsync<DbUpdateException>())
            .WithInnerException<RefusedByTheDatabase>();
    }

    [TestMethod]
    public void SaveChanges_RefusedForAnotherReason_PassesTheProvidersExceptionOn()
    {
        var refusal = new Refusal(context => Refused(context, ForeignKeyViolation));
        using TestDbContext context = ContextWith(refusal);
        context.Add(NewThingEntity());

        Action act = () => context.SaveChanges();

        act.Should().ThrowExactly<DbUpdateException>().WithInnerException<RefusedByTheDatabase>();
    }

    [TestMethod]
    public async Task SaveChangesAsync_RefusedWithoutASqlState_PassesTheProvidersExceptionOn()
    {
        var refusal = new Refusal(context => Refused(context, sqlState: null));
        await using TestDbContext context = ContextWith(refusal);
        context.Add(NewThingEntity());

        Func<Task> act = () => context.SaveChangesAsync(CancellationToken);

        await act.Should().ThrowExactlyAsync<DbUpdateException>();
    }

    [TestMethod]
    public async Task SaveChangesAsync_FailedOutsideTheDatabase_PassesTheExceptionOn()
    {
        var refusal = new Refusal(_ => new DbUpdateException("failed", new InvalidOperationException("no database error")));
        await using TestDbContext context = ContextWith(refusal);
        context.Add(NewThingEntity());

        Func<Task> act = () => context.SaveChangesAsync(CancellationToken);

        (await act.Should().ThrowExactlyAsync<DbUpdateException>())
            .WithInnerException<InvalidOperationException>();
    }

    [TestMethod]
    public async Task AddAsync_WhenAnotherWriterTakesTheKeyAfterThePreCheck_ThrowsEntityAlreadyExists()
    {
        // The repository looks for the id before it inserts. A second writer that inserts the
        // same id between the look and the insert is only seen by the database.
        var refusal = new Refusal(context => Refused(context, UniqueViolation)) { Armed = false };
        IServiceProvider services = GetServices(builder => UseOptionsWith(builder, refusal));
        var repository = services.GetRequiredService<IRepository<ITestThing>>();
        DateTimeOffset now = DateTimeOffset.UtcNow;
        var thing = new TestThing { Id = Guid.NewGuid(), CreatedAt = now, UpdatedAt = now, Name = "contested" };

        refusal.Armed = true;
        Func<Task> act = () => repository.AddAsync(thing, CancellationToken);

        await act.Should().ThrowAsync<EntityAlreadyExistsException>();
        refusal.Armed = false;
        services.GetRequiredService<ITransaction>().IsActive.Should().BeFalse("the refused unit of work is over");
        (await repository.AddAsync(thing, CancellationToken)).Id.Should().Be(thing.Id);
    }

    private static TestThingEntity NewThingEntity()
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        return new TestThingEntity { Id = Guid.NewGuid(), CreatedAt = now, UpdatedAt = now, Name = "thing" };
    }

    private static DbUpdateException Refused(DbContext context, string? sqlState)
        => new("refused", new RefusedByTheDatabase(sqlState), [.. context.ChangeTracker.Entries()]);

    private TestDbContext ContextWith(Refusal refusal, params Type[] additionalEntities)
        => GetServices(builder =>
        {
            UseOptionsWith(builder, refusal);
            builder.RegisterModule(new StorageFoundationModule<TestDbContext>(typeof(Module).Assembly, additionalEntities));
        }).GetRequiredService<TestDbContext>();

    private static void UseOptionsWith(ContainerBuilder builder, IInterceptor interceptor)
        => builder.Register<DbContextOptions<TestDbContext>>(_ => new DbContextOptionsBuilder<TestDbContext>()
                .UseInMemoryDatabase("core-storage-unique-" + Guid.NewGuid())
                // One of the tests adds a row type to the model; a cached model of another test
                // would not know it.
                .EnableServiceProviderCaching(false)
                .ConfigureWarnings(warnings => warnings.Ignore(InMemoryEventId.TransactionIgnoredWarning))
                .AddInterceptors(interceptor)
                .Options)
            .SingleInstance();

    /// <summary>What a relational provider throws for a statement the database refused.</summary>
    private sealed class RefusedByTheDatabase : DbException
    {
        public RefusedByTheDatabase(string? sqlState)
            : base("The database refused the statement.")
        {
            SqlState = sqlState;
        }

        public override string? SqlState { get; }
    }

    /// <summary>Refuses every save while armed, with the exception the test asks for.</summary>
    private sealed class Refusal : SaveChangesInterceptor
    {
        private readonly Func<DbContext, DbUpdateException> refuse;

        public Refusal(Func<DbContext, DbUpdateException> refuse)
        {
            this.refuse = refuse;
        }

        public bool Armed { get; set; } = true;

        public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
            => Armed ? throw Failure(eventData) : base.SavingChanges(eventData, result);

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
            => Armed ? throw Failure(eventData) : base.SavingChangesAsync(eventData, result, cancellationToken);

        private DbUpdateException Failure(DbContextEventData eventData)
            => refuse(eventData.Context ?? throw new InvalidOperationException("The save has no context."));
    }
}
