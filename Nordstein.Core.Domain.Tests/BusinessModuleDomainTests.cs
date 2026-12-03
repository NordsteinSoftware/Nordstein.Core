using System.Reflection;
using Autofac;
using AwesomeAssertions;
using Nordstein.Core.Common.Modules;
using Nordstein.Core.Domain.Events;

namespace Nordstein.Core.Domain.Tests;

/// <summary>
/// The domain part of a business module's declaration (ADR 0011).
/// </summary>
[TestClass]
public sealed class BusinessModuleDomainTests
{
    [TestMethod]
    public void UseDomain_InABusinessModule_DiscoversTheModulesDomainAndBringsTheFoundation()
    {
        var builder = new ContainerBuilder();
        builder.RegisterType<TestEntityRepository>().As<IRepository<ITestEntity>>().SingleInstance();
        builder.RegisterModule(new DomainModule(typeof(ITestEntity).Assembly));
        using IContainer container = builder.Build();

        container.Resolve<ITestEntity>().Id.Should().NotBe(Guid.Empty);
        container.IsRegistered<IEntityEventService>().Should().BeTrue();
        container.Resolve<IBusinessModuleCatalog>().Modules.Select(module => module.Key).Should().Equal("things");
    }

    [TestMethod]
    public void UseDomain_ReturnsTheDeclaration_SoThatPartsChain()
    {
        var module = new DomainModule(typeof(ITestEntity).Assembly);
        var builder = new ContainerBuilder();
        builder.RegisterModule(module);
        using IContainer container = builder.Build();

        module.Returned.Should().BeSameAs(module.Given);
    }

    [TestMethod]
    public void UseDomain_NullDeclaration_Throws()
    {
#pragma warning disable CS8625 // WHY: the guard under test is reachable only with the null the annotations forbid.
        Action act = () => BusinessModuleDomainExtensions.UseDomain(null, typeof(ITestEntity).Assembly);
#pragma warning restore CS8625

        act.Should().Throw<ArgumentNullException>().WithParameterName("module");
    }

    [TestMethod]
    public void UseDomain_NullAssemblies_Throws()
    {
        var builder = new ContainerBuilder();
#pragma warning disable CS8625 // WHY: the guard under test is reachable only with the null the annotations forbid.
        builder.RegisterModule(new DomainModule(null));
#pragma warning restore CS8625

        Action act = () => builder.Build().Dispose();

        act.Should().Throw<ArgumentNullException>().WithParameterName("domainAssemblies");
    }

    [TestMethod]
    public void UseDomain_WithoutAnAssembly_Throws()
    {
        var builder = new ContainerBuilder();
        builder.RegisterModule(new DomainModule());

        Action act = () => builder.Build().Dispose();

        act.Should().Throw<ArgumentException>().WithParameterName("domainAssemblies");
    }

    private sealed class DomainModule : BusinessModule
    {
        private readonly Assembly[] assemblies;

        public DomainModule(params Assembly[] assemblies)
            : base("things")
        {
            this.assemblies = assemblies;
        }

        public IBusinessModuleBuilder? Given { get; private set; }

        public IBusinessModuleBuilder? Returned { get; private set; }

        protected override void Declare(IBusinessModuleBuilder module)
        {
            Given = module;
            Returned = module.UseDomain(assemblies);
        }
    }
}
