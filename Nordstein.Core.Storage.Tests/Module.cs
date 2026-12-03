using Autofac;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using NSubstitute;
using Nordstein.Core.Common.Actors;
using Nordstein.Core.Common.Time;
using Nordstein.Core.Domain.Events;
using Nordstein.Core.Testing.Time;

namespace Nordstein.Core.Storage.Tests;

/// <summary>
/// Wires the storage foundation over an in-memory <see cref="TestDbContext"/> for the tests: the
/// discovery module, an explicit mapper registration, the in-memory provider options, and a stub
/// <see cref="IEntityEventService"/> (the foundation depends on it; the domain event pipeline is not
/// under test here).
/// </summary>
public sealed class Module : Autofac.Module
{
    protected override void Load(ContainerBuilder builder)
    {
        base.Load(builder);
        builder.RegisterModule<TestSupportModule>();
        builder.RegisterModule(new StorageFoundationModule<TestDbContext>(typeof(Module).Assembly));
    }
}

/// <summary>
/// Everything the stored entities of this assembly need around them, without the storage
/// foundation: a test that composes the storage another way (through a business module) takes
/// this module and registers the foundation itself.
/// </summary>
internal sealed class TestSupportModule : Autofac.Module
{
    protected override void Load(ContainerBuilder builder)
    {
        base.Load(builder);

        // The foundation stamps UpdatedAt from the container's clock; a test pins it through this
        // instance. It starts at the container's creation, so rows a test builds from the system
        // clock and rows the repositories stamp stay in the same era.
        builder.Register(_ => new ManualClock(DateTimeOffset.UtcNow)).AsSelf().As<IClock>().SingleInstance();

        // The foundation stamps CreatedBy and UpdatedBy from the container's actor context; a test
        // names the actor through this instance. Until it does, the system actor writes.
        builder.RegisterType<SwitchableActorContext>().AsSelf().As<IActorContext>().SingleInstance();

        // One per container: a test arms the lock hook through the instance its repository holds.
        builder.RegisterType<ArchiveLockProbe>().AsSelf().SingleInstance();

        builder.RegisterInstance(Substitute.For<IEntityEventService>())
            .As<IEntityEventService>()
            .SingleInstance();

        builder.RegisterType<TestThingMapper>()
            .As<IMapper<ITestThing, TestThingEntity>>()
            .InstancePerDependency();

        builder.RegisterType<TestCachedThingMapper>()
            .As<IMapper<ITestCachedThing, TestCachedThingEntity>>()
            .InstancePerDependency();

        builder.RegisterType<TestDocMapper>()
            .As<IMapper<ITestDoc, TestDocEntity>>()
            .InstancePerDependency();

        builder.RegisterType<TestLockedDocMapper>()
            .As<IMapper<ITestLockedDoc, TestLockedDocEntity>>()
            .InstancePerDependency();

        builder.RegisterType<TestOwnerMapper>()
            .As<IMapper<ITestOwner, TestOwnerEntity>>()
            .InstancePerDependency();

        builder.RegisterType<TestGuardedThingMapper>()
            .As<IMapper<ITestGuardedThing, TestGuardedThingEntity>>()
            .InstancePerDependency();

        builder.Register<DbContextOptions<TestDbContext>>(_ =>
        {
            var options = new DbContextOptionsBuilder<TestDbContext>();
            options.UseInMemoryDatabase("core-storage-tests-" + Guid.NewGuid());
            // The in-memory provider has no real transactions; silence the warning so the single
            // EF transaction path (ITransaction.InvokeAsync) is a no-op.
            options.ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning));
            return options.Options;
        }).SingleInstance();
    }
}
