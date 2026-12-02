using Autofac;
using Autofac.Core;
using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Nordstein.Core.Common.Tenancy;
using Nordstein.Core.Common.Tenancy.Internal;
using Nordstein.Core.Testing;

namespace Nordstein.Core.Common.Tests.Tenancy;

/// <summary>
/// The tenant scope: what "one instance per tenant" means in a container that serves one tenant
/// and in one that serves several, and where a tenant scope may be begun (ADR 0010).
/// </summary>
[TestClass]
public sealed class TenantScopeTests : BaseTest<Module>
{
    [TestMethod]
    public void InstancePerTenant_WithoutATenantScope_IsOneInstanceForTheContainer()
    {
        ILifetimeScope container = Container(builder => builder.RegisterType<Ledger>().InstancePerTenant());
        using ILifetimeScope unitOfWork = container.BeginLifetimeScope();

        Ledger fromContainer = container.Resolve<Ledger>();

        container.Resolve<Ledger>().Should().BeSameAs(fromContainer);
        unitOfWork.Resolve<Ledger>().Should().BeSameAs(fromContainer, "a container without tenant scopes serves one tenant");
    }

    [TestMethod]
    public void InstancePerTenant_InTwoTenantScopes_IsOneInstanceEach()
    {
        ILifetimeScope container = Container(builder => builder.RegisterType<Ledger>().InstancePerTenant());
        using ILifetimeScope north = container.BeginTenantScope(_ => { });
        using ILifetimeScope south = container.BeginTenantScope(_ => { });
        using ILifetimeScope unitOfWork = north.BeginLifetimeScope();
        using ILifetimeScope nested = unitOfWork.BeginLifetimeScope();

        Ledger ofNorth = north.Resolve<Ledger>();

        north.Resolve<Ledger>().Should().BeSameAs(ofNorth);
        unitOfWork.Resolve<Ledger>().Should().BeSameAs(ofNorth);
        nested.Resolve<Ledger>().Should().BeSameAs(ofNorth);
        south.Resolve<Ledger>().Should().NotBeSameAs(ofNorth);
    }

    [TestMethod]
    public void InstancePerTenant_ResolvedOutsideEveryTenantScope_IsNoTenantsInstance()
    {
        ILifetimeScope container = Container(builder => builder.RegisterType<Ledger>().InstancePerTenant());
        using ILifetimeScope north = container.BeginTenantScope(_ => { });

        container.Resolve<Ledger>().Should().NotBeSameAs(north.Resolve<Ledger>());
    }

    [TestMethod]
    public void InstancePerTenant_OfAComponentThatDependsOnTenantRegistrations_GetsItsOwnTenants()
    {
        ILifetimeScope container = Container(builder => builder.RegisterType<Archive>().InstancePerTenant());
        using ILifetimeScope north = container.BeginTenantScope(builder => builder.RegisterInstance(new ArchiveLocation("north")));
        using ILifetimeScope south = container.BeginTenantScope(builder => builder.RegisterInstance(new ArchiveLocation("south")));
        using ILifetimeScope unitOfWork = south.BeginLifetimeScope();

        north.Resolve<Archive>().Location.Name.Should().Be("north");
        unitOfWork.Resolve<Archive>().Location.Name.Should().Be("south");
    }

    [TestMethod]
    public void InstancePerTenant_OfAComponentWhoseTenantRegistrationIsMissing_FailsOutsideATenantScope()
    {
        // What makes a deployment of several tenants fail loudly: what only a tenant has is
        // registered only in tenant scopes, so nothing per tenant can be built without one.
        ILifetimeScope container = Container(builder => builder.RegisterType<Archive>().InstancePerTenant());

        Action act = () => container.Resolve<Archive>();

        act.Should().Throw<DependencyResolutionException>();
    }

    [TestMethod]
    public void InstancePerTenant_OnAnOpenGeneric_IsOneInstancePerTenantAndClosedType()
    {
        ILifetimeScope container = Container(builder => builder.RegisterGeneric(typeof(Tally<>)).InstancePerTenant());
        using ILifetimeScope north = container.BeginTenantScope(_ => { });
        using ILifetimeScope south = container.BeginTenantScope(_ => { });

        north.Resolve<Tally<int>>().Should().BeSameAs(north.Resolve<Tally<int>>());
        north.Resolve<Tally<int>>().Should().NotBeSameAs(south.Resolve<Tally<int>>());
        north.Resolve<Tally<string>>().Should().NotBeNull();
    }

    [TestMethod]
    public void SingleInstance_InTwoTenantScopes_StaysOneForTheProcess()
    {
        ILifetimeScope container = Container(builder => builder.RegisterType<Ledger>().SingleInstance());
        using ILifetimeScope north = container.BeginTenantScope(_ => { });
        using ILifetimeScope south = container.BeginTenantScope(_ => { });

        north.Resolve<Ledger>().Should().BeSameAs(south.Resolve<Ledger>());
    }

    [TestMethod]
    public void BeginTenantScope_WhenDisposed_DisposesThatTenantsInstancesOnly()
    {
        ILifetimeScope container = Container(builder => builder.RegisterType<Ledger>().InstancePerTenant());
        ILifetimeScope north = container.BeginTenantScope(_ => { });
        using ILifetimeScope south = container.BeginTenantScope(_ => { });
        Ledger ofNorth = north.Resolve<Ledger>();
        Ledger ofSouth = south.Resolve<Ledger>();
        Ledger ofContainer = container.Resolve<Ledger>();

        north.Dispose();

        ofNorth.IsDisposed.Should().BeTrue();
        ofSouth.IsDisposed.Should().BeFalse();
        ofContainer.IsDisposed.Should().BeFalse();
    }

    [TestMethod]
    public void BeginTenantScope_WhenTheContainerIsDisposedFirst_KeepsItsInstancesUntilItIsDisposedItself()
    {
        // The caller owns a tenant scope: the container does not end it.
        IContainer container = BuildContainer(builder => builder.RegisterType<Ledger>().InstancePerTenant());
        ILifetimeScope north = container.BeginTenantScope(_ => { });
        Ledger ofNorth = north.Resolve<Ledger>();

        container.Dispose();
        bool disposedWithTheContainer = ofNorth.IsDisposed;
        north.Dispose();

        disposedWithTheContainer.Should().BeFalse();
        ofNorth.IsDisposed.Should().BeTrue();
    }

    [TestMethod]
    public void BeginTenantScope_InsideAUnitOfWork_Throws()
    {
        ILifetimeScope container = Container(_ => { });
        using ILifetimeScope unitOfWork = container.BeginLifetimeScope();

        Action act = () => unitOfWork.BeginTenantScope(_ => { });

        act.Should().Throw<InvalidOperationException>().WithMessage("*begun on the container*");
    }

    [TestMethod]
    public void BeginTenantScope_InsideATenantScope_Throws()
    {
        ILifetimeScope container = Container(_ => { });
        using ILifetimeScope north = container.BeginTenantScope(_ => { });

        Action act = () => north.BeginTenantScope(_ => { });

        act.Should().Throw<InvalidOperationException>().WithMessage("*begun on the container*");
    }

    [TestMethod]
    public void BeginTenantScope_NullContainer_Throws()
    {
#pragma warning disable CS8625 // WHY: the guard under test is reachable only with the null the annotations forbid.
        Action act = () => TenantScopeExtensions.BeginTenantScope(null, _ => { });
#pragma warning restore CS8625

        act.Should().Throw<ArgumentNullException>().WithParameterName("container");
    }

    [TestMethod]
    public void BeginTenantScope_NullConfiguration_Throws()
    {
        ILifetimeScope container = Container(_ => { });

#pragma warning disable CS8625 // WHY: the guard under test is reachable only with the null the annotations forbid.
        Action act = () => container.BeginTenantScope(null);
#pragma warning restore CS8625

        act.Should().Throw<ArgumentNullException>().WithParameterName("configure");
    }

    [TestMethod]
    public void BeginTenantScope_WhenTheConfigurationThrows_PassesTheExceptionOnAndLeavesTheContainerUsable()
    {
        ILifetimeScope container = Container(builder => builder.RegisterType<Ledger>().InstancePerTenant());

        Action act = () => container.BeginTenantScope(_ => throw new FormatException("bad tenant settings"));

        act.Should().Throw<FormatException>();
        using ILifetimeScope north = container.BeginTenantScope(_ => { });
        north.Resolve<Ledger>().Should().NotBeNull();
    }

    [TestMethod]
    public void BeginTenantScope_OnADisposedContainer_Throws()
    {
        IContainer container = BuildContainer(builder => builder.RegisterType<Ledger>().InstancePerTenant());
        container.Dispose();

        Action act = () => container.BeginTenantScope(_ => { });

        act.Should().Throw<ObjectDisposedException>();
    }

    [TestMethod]
    public void InstancePerTenant_ResolvedByManyUnitsOfWorkAtOnce_IsStillOneInstancePerTenant()
    {
        ILifetimeScope container = Container(builder => builder.RegisterType<Ledger>().InstancePerTenant());
        using ILifetimeScope north = container.BeginTenantScope(_ => { });
        Ledger[] resolved = new Ledger[64];

        Parallel.For(0, resolved.Length, index =>
        {
            using ILifetimeScope unitOfWork = north.BeginLifetimeScope();
            resolved[index] = unitOfWork.Resolve<Ledger>();
        });

        resolved.Distinct().Should().ContainSingle();
    }

    [TestMethod]
    public void InstancePerTenant_RegisteredInATenantScopesOwnCallback_IsOneInstanceForThatTenant()
    {
        ILifetimeScope container = Container(_ => { });
        using ILifetimeScope north = container.BeginTenantScope(
            builder => builder.RegisterType<Ledger>().InstancePerTenant());
        using ILifetimeScope south = container.BeginTenantScope(
            builder => builder.RegisterType<Ledger>().InstancePerTenant());
        using ILifetimeScope unitOfWork = north.BeginLifetimeScope();

        unitOfWork.Resolve<Ledger>().Should().BeSameAs(north.Resolve<Ledger>());
        south.Resolve<Ledger>().Should().NotBeSameAs(north.Resolve<Ledger>());
        container.IsRegistered<Ledger>().Should().BeFalse();
    }

    [TestMethod]
    public void InstancePerTenant_RegisteredInTheCallbackOfAnotherScope_IsOneInstanceForThatScopeAsSingleInstanceIs()
    {
        // A module registered in the callback of a child scope, not in the container: the
        // component is kept by the scope that holds its registration and ends with it, exactly
        // as a SingleInstance registration made there.
        ILifetimeScope container = Container(_ => { });
        ILifetimeScope first = container.BeginLifetimeScope(
            builder => builder.RegisterType<Ledger>().InstancePerTenant());
        using ILifetimeScope second = container.BeginLifetimeScope(
            builder => builder.RegisterType<Ledger>().InstancePerTenant());
        Ledger ofFirst = first.Resolve<Ledger>();
        using ILifetimeScope inner = first.BeginLifetimeScope();
        Ledger fromInside = inner.Resolve<Ledger>();
        Ledger ofSecond = second.Resolve<Ledger>();

        first.Dispose();

        fromInside.Should().BeSameAs(ofFirst);
        ofSecond.Should().NotBeSameAs(ofFirst);
        ofFirst.IsDisposed.Should().BeTrue();
        ofSecond.IsDisposed.Should().BeFalse();
    }

    [TestMethod]
    public void InstancePerTenant_RegisteredInTheCallbackOfAUnitOfWork_StaysInThatUnitOfWork()
    {
        ILifetimeScope container = Container(_ => { });
        using ILifetimeScope north = container.BeginTenantScope(_ => { });
        ILifetimeScope unitOfWork = north.BeginLifetimeScope(
            builder => builder.RegisterType<Ledger>().InstancePerTenant());
        Ledger ofTheUnitOfWork = unitOfWork.Resolve<Ledger>();

        unitOfWork.Dispose();

        ofTheUnitOfWork.IsDisposed.Should().BeTrue();
        north.IsRegistered<Ledger>().Should().BeFalse();
    }

    [TestMethod]
    public void TenantScopeLifetime_NullScope_Throws()
    {
        IComponentLifetime lifetime = new TenantScopeLifetime();

#pragma warning disable CS8625 // WHY: the guard under test is reachable only with the null the annotations forbid.
        Action act = () => lifetime.FindScope(null);
#pragma warning restore CS8625

        act.Should().Throw<ArgumentNullException>().WithParameterName("mostNestedVisibleScope");
    }

    [TestMethod]
    public void InstancePerTenant_NullRegistration_Throws()
    {
#pragma warning disable CS8625 // WHY: the guard under test is reachable only with the null the annotations forbid.
        Action act = () => TenantScopeExtensions.InstancePerTenant<object, object, object>(null);
#pragma warning restore CS8625

        act.Should().Throw<ArgumentNullException>().WithParameterName("registration");
    }

    private ILifetimeScope Container(Action<ContainerBuilder> configure)
        => GetServices(configure).GetRequiredService<ILifetimeScope>();

    private sealed class Ledger : IDisposable
    {
        public bool IsDisposed { get; private set; }

        public void Dispose() => IsDisposed = true;
    }

    private sealed record ArchiveLocation(string Name);

    private sealed class Archive
    {
        public Archive(ArchiveLocation location)
        {
            Location = location;
        }

        public ArchiveLocation Location { get; }
    }

    private sealed class Tally<T>;
}
