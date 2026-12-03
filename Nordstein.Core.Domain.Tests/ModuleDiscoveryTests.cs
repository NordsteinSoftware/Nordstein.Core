using System.ComponentModel.DataAnnotations;
using Autofac;
using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Nordstein.Core.Testing;

namespace Nordstein.Core.Domain.Tests;

[TestClass]
public sealed class ModuleDiscoveryTests : BaseTest<Module>
{
    [TestMethod]
    public void Module_ResolvingDiscoveredEntity_ResolvesFromAssemblyScan()
    {
        IServiceProvider services = GetServices();

        var entity = services.GetRequiredService<ITestEntity>();

        entity.Id.Should().NotBe(Guid.Empty);
    }

    [TestMethod]
    public void Module_ResolvingEntityFailingActivationValidation_Throws()
    {
        // The module registers each discovered entity with an OnActivated hook that runs
        // Validator.ValidateObject on the resolved instance. Resolving an entity whose Validate
        // always fails must therefore throw, with the ValidationException surfaced in the chain
        // (Autofac wraps activation failures in a DependencyResolutionException). If the hook were
        // removed, this resolution would succeed and the test would fail.
        IServiceProvider services = GetServices(builder =>
            builder.RegisterInstance(Substitute.For<IRepository<IAlwaysInvalidEntity>>())
                .As<IRepository<IAlwaysInvalidEntity>>());

        var act = () => services.GetRequiredService<IAlwaysInvalidEntity>();

        act.Should().Throw<Exception>().Where(exception => ContainsValidationException(exception));
    }

    [TestMethod]
    public async Task Module_DiscoversDomainObjectGenerator_ResolvesAndCreates()
    {
        IServiceProvider services = GetServices();

        var generator = services.GetRequiredService<IDomainObjectGenerator<ITestValueObject>>();
        ITestValueObject created = await generator.CreateAsync(CancellationToken);

        created.Should().NotBeNull();
    }

    [TestMethod]
    public void Module_OfAnAssemblyInTwoSiblingScopesBelowAContainerThatHasTheModule_DiscoversItInEach()
    {
        // The container's record of what is registered must not be changed by a child scope:
        // the sibling would take the first scope's types for registered and leave them out.
        // The container registers the module for an assembly that holds no domain type.
        var root = new ContainerBuilder();
        root.RegisterInstance(Substitute.For<IRepository<ITestEntity>>()).As<IRepository<ITestEntity>>();
        root.RegisterModule(new Nordstein.Core.Domain.Module(typeof(Nordstein.Core.Common.Module).Assembly));
        using IContainer container = root.Build();
        using ILifetimeScope first = container.BeginLifetimeScope(builder =>
            builder.RegisterModule(new Nordstein.Core.Domain.Module(typeof(ITestEntity).Assembly)));
        using ILifetimeScope second = container.BeginLifetimeScope(builder =>
            builder.RegisterModule(new Nordstein.Core.Domain.Module(typeof(ITestEntity).Assembly)));

        first.Resolve<IEnumerable<IDomainEntityGenerator<ITestEntity>>>().Should().ContainSingle();
        second.Resolve<IEnumerable<IDomainEntityGenerator<ITestEntity>>>().Should().ContainSingle();
        container.IsRegistered<IDomainEntityGenerator<ITestEntity>>().Should().BeFalse();
    }

    [TestMethod]
    public void Module_RegisteredAgainInAChildScopeOfAContainerThatHasTheAssembly_AddsNothingTwice()
    {
        var root = new ContainerBuilder();
        root.RegisterInstance(Substitute.For<IRepository<ITestEntity>>()).As<IRepository<ITestEntity>>();
        root.RegisterModule(new Nordstein.Core.Domain.Module(typeof(ITestEntity).Assembly));
        using IContainer container = root.Build();
        using ILifetimeScope scope = container.BeginLifetimeScope(builder =>
            builder.RegisterModule(new Nordstein.Core.Domain.Module(typeof(ITestEntity).Assembly)));

        scope.Resolve<IEnumerable<IDomainEntityGenerator<ITestEntity>>>().Should().ContainSingle();
    }

    private static bool ContainsValidationException(Exception exception)
    {
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            if (current is ValidationException)
            {
                return true;
            }
        }

        return false;
    }
}
