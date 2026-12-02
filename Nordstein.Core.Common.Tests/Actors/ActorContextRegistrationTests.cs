using Autofac;
using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Nordstein.Core.Common.Actors;
using Nordstein.Core.Testing;

namespace Nordstein.Core.Common.Tests.Actors;

[TestClass]
public sealed class ActorContextRegistrationTests : BaseTest<Module>
{
    [TestMethod]
    public void Default_Current_IsTheSystemActor()
    {
        IActorContext actors = GetServices().GetRequiredService<IActorContext>();

        actors.Current.Should().BeSameAs(Actor.System);
    }

    [TestMethod]
    public void Default_ResolvedTwice_IsOneInstance()
    {
        IServiceProvider services = GetServices();

        services.GetRequiredService<IActorContext>()
            .Should().BeSameAs(services.GetRequiredService<IActorContext>());
    }

    [TestMethod]
    public void ProductRegistration_AfterTheModule_ReplacesTheDefault()
    {
        var user = new Actor(Guid.CreateVersion7(), ActorKind.User);

        IActorContext actors = GetServices(builder =>
                builder.RegisterInstance(new FixedActorContext(user)).As<IActorContext>())
            .GetRequiredService<IActorContext>();

        actors.Current.Should().Be(user);
    }

    [TestMethod]
    public void ProductRegistration_BeforeTheModule_KeepsTheDefaultOut()
    {
        var service = new Actor(Guid.CreateVersion7(), ActorKind.Service);
        var builder = new ContainerBuilder();
        builder.RegisterInstance(new FixedActorContext(service)).As<IActorContext>();
        builder.RegisterModule<Common.Module>();
        using IContainer container = builder.Build();

        IActorContext[] all = [.. container.Resolve<IEnumerable<IActorContext>>()];

        all.Should().ContainSingle().Which.Current.Should().Be(service);
    }

    private sealed class FixedActorContext : IActorContext
    {
        public FixedActorContext(Actor current)
        {
            Current = current;
        }

        public Actor Current { get; }
    }
}
