using AwesomeAssertions;
using Autofac;
using Microsoft.Extensions.DependencyInjection;
using Nordstein.Core.Common.Tenancy;
using Nordstein.Core.Domain.Events;
using Nordstein.Core.Testing;

namespace Nordstein.Core.Domain.Tests;

[TestClass]
public sealed class EntityEventServiceTests : BaseTest<Module>
{
    [TestMethod]
    public void Subscribe_WithNonCancellableToken_ThrowsArgumentException()
    {
        IServiceProvider services = GetServices();
        var events = services.GetRequiredService<IEntityEventService>();

        FluentActions.Invoking(() => events.Subscribe(CancellationToken.None))
            .Should().Throw<ArgumentException>()
            .Which.ParamName.Should().Be("cancellationToken");
    }

    [TestMethod]
    public void Notify_WithNoSubscribers_DoesNotThrow()
    {
        IServiceProvider services = GetServices();
        var events = services.GetRequiredService<IEntityEventService>();

        FluentActions.Invoking(() =>
                events.Notify(new EntityChangedEvent(Guid.NewGuid(), typeof(ITestEntity), EntityChangeType.Added)))
            .Should().NotThrow();
    }

    [TestMethod]
    public async Task Notify_WithMultipleUnfilteredSubscribers_DeliversToAll()
    {
        IServiceProvider services = GetServices();
        var events = services.GetRequiredService<IEntityEventService>();
        using var cancellation = new CancellationTokenSource();
        var first = events.Subscribe(cancellation.Token);
        var second = events.Subscribe(cancellation.Token);
        var expected = new EntityChangedEvent(Guid.NewGuid(), typeof(ITestEntity), EntityChangeType.Updated);

        events.Notify(expected);

        (await first.ReadAsync(CancellationToken)).Should().Be(expected);
        (await second.ReadAsync(CancellationToken)).Should().Be(expected);
    }

    [TestMethod]
    public void Dispose_WithActiveSubscriber_CompletesReader()
    {
        var builder = new ContainerBuilder();
        builder.RegisterType<TestEntityRepository>().As<IRepository<ITestEntity>>().SingleInstance();
        builder.RegisterModule(new Domain.Module(typeof(Module).Assembly));
        var container = builder.Build();
        var events = container.Resolve<IEntityEventService>();
        using var cancellation = new CancellationTokenSource();
        var reader = events.Subscribe(cancellation.Token);

        container.Dispose();

        reader.Completion.IsCompleted.Should().BeTrue();
    }

    [TestMethod]
    public async Task Notify_InOneTenantScope_ReachesThatTenantsSubscribersOnly()
    {
        ILifetimeScope container = GetServices().GetRequiredService<ILifetimeScope>();
        using ILifetimeScope north = container.BeginTenantScope(_ => { });
        using ILifetimeScope south = container.BeginTenantScope(_ => { });
        using ILifetimeScope northWork = north.BeginLifetimeScope();
        using var cancellation = new CancellationTokenSource();
        var inNorth = north.Resolve<IEntityEventService>().Subscribe(cancellation.Token);
        var inSouth = south.Resolve<IEntityEventService>().Subscribe(cancellation.Token);
        var inTheContainer = container.Resolve<IEntityEventService>().Subscribe(cancellation.Token);
        var change = new EntityChangedEvent(Guid.NewGuid(), typeof(ITestEntity), EntityChangeType.Added);

        // From a unit of work of the north: it shares the north's service.
        northWork.Resolve<IEntityEventService>().Notify(change);

        (await inNorth.ReadAsync(CancellationToken)).Should().Be(change);
        inSouth.TryRead(out _).Should().BeFalse();
        inTheContainer.TryRead(out _).Should().BeFalse();
    }

    [TestMethod]
    public void Dispose_OfATenantScope_CompletesThatTenantsReadersOnly()
    {
        ILifetimeScope container = GetServices().GetRequiredService<ILifetimeScope>();
        ILifetimeScope north = container.BeginTenantScope(_ => { });
        using ILifetimeScope south = container.BeginTenantScope(_ => { });
        using var cancellation = new CancellationTokenSource();
        var inNorth = north.Resolve<IEntityEventService>().Subscribe(cancellation.Token);
        var inSouth = south.Resolve<IEntityEventService>().Subscribe(cancellation.Token);

        north.Dispose();

        inNorth.Completion.IsCompleted.Should().BeTrue();
        inSouth.Completion.IsCompleted.Should().BeFalse();
    }
}
