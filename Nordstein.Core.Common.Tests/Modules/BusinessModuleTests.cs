using Autofac;
using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Nordstein.Core.Common.Modules;
using Nordstein.Core.Testing;

namespace Nordstein.Core.Common.Tests.Modules;

/// <summary>
/// The business module declaration: what a module's key may be, how modules reach the catalogue,
/// the order the catalogue gives them, and the declarations that stop the boot (ADR 0011).
/// </summary>
[TestClass]
public sealed class BusinessModuleTests : BaseTest<Module>
{
    [TestMethod]
    [DataRow("sales")]
    [DataRow("a")]
    [DataRow("quality_management")]
    [DataRow("stock2")]
    [DataRow("m2_x9")]
    [DataRow("abcdefghijklmnopqrstuvwxyz012345")]
    public void Descriptor_ValidKey_IsAccepted(string key)
    {
        var descriptor = new BusinessModuleDescriptor(key, []);

        descriptor.Key.Should().Be(key);
        descriptor.DependsOn.Should().BeEmpty();
    }

    [TestMethod]
    [DataRow("")]
    [DataRow(" ")]
    [DataRow("Sales")]
    [DataRow("2sales")]
    [DataRow("_sales")]
    [DataRow("sales_")]
    [DataRow("sales__orders")]
    [DataRow("sales-orders")]
    [DataRow("sales orders")]
    [DataRow("sales.orders")]
    [DataRow("verkäufe")]
    [DataRow("abcdefghijklmnopqrstuvwxyz0123456")]
    [DataRow("public")]
    [DataRow("information_schema")]
    [DataRow("pg_catalog")]
    [DataRow("pg_sales")]
    public void Descriptor_InvalidKey_Throws(string key)
    {
        Action act = () => _ = new BusinessModuleDescriptor(key, []);

        act.Should().Throw<ArgumentException>().WithParameterName("key");
    }

    [TestMethod]
    public void Descriptor_NullKey_Throws()
    {
#pragma warning disable CS8625 // WHY: the guard under test is reachable only with the null the annotations forbid.
        Action act = () => _ = new BusinessModuleDescriptor(null, []);
#pragma warning restore CS8625

        act.Should().Throw<ArgumentNullException>().WithParameterName("key");
    }

    [TestMethod]
    public void Descriptor_NullDependencies_Throws()
    {
#pragma warning disable CS8625 // WHY: the guard under test is reachable only with the null the annotations forbid.
        Action act = () => _ = new BusinessModuleDescriptor("sales", null);
#pragma warning restore CS8625

        act.Should().Throw<ArgumentNullException>().WithParameterName("dependsOn");
    }

    [TestMethod]
    public void Descriptor_InvalidDependencyKey_Throws()
    {
        Action act = () => _ = new BusinessModuleDescriptor("sales", ["Parties"]);

        act.Should().Throw<ArgumentException>().WithParameterName("dependsOn");
    }

    [TestMethod]
    public void Descriptor_NullDependencyKey_Throws()
    {
#pragma warning disable CS8625 // WHY: the guard under test is reachable only with the null the annotations forbid.
        Action act = () => _ = new BusinessModuleDescriptor("sales", [null]);
#pragma warning restore CS8625

        act.Should().Throw<ArgumentException>().WithParameterName("dependsOn");
    }

    [TestMethod]
    public void Descriptor_ThatDependsOnItself_Throws()
    {
        Action act = () => _ = new BusinessModuleDescriptor("sales", ["sales"]);

        act.Should().Throw<ArgumentException>().WithParameterName("dependsOn");
    }

    [TestMethod]
    public void Descriptor_WithRepeatedDependencies_KeepsEachOnceInKeyOrder()
    {
        var descriptor = new BusinessModuleDescriptor("sales", ["stock", "parties", "stock"]);

        descriptor.DependsOn.Should().Equal("parties", "stock");
    }

    [TestMethod]
    public void Descriptor_DoesNotFollowTheCallersCollection()
    {
        var dependencies = new List<string> { "parties" };
        var descriptor = new BusinessModuleDescriptor("sales", dependencies);

        dependencies.Add("stock");

        descriptor.DependsOn.Should().Equal("parties");
    }

    [TestMethod]
    public void Descriptor_WithTheSameKeyAndDependencies_IsEqual()
    {
        var first = new BusinessModuleDescriptor("sales", ["parties", "stock"]);
        var second = new BusinessModuleDescriptor("sales", ["stock", "parties"]);

        first.Should().Be(second);
        first.GetHashCode().Should().Be(second.GetHashCode());
    }

    [TestMethod]
    public void Descriptor_WithOtherDependenciesOrAnotherKey_IsNotEqual()
    {
        var sales = new BusinessModuleDescriptor("sales", ["parties"]);

        sales.Should().NotBe(new BusinessModuleDescriptor("sales", []));
        sales.Should().NotBe(new BusinessModuleDescriptor("stock", ["parties"]));
        sales.Equals(null).Should().BeFalse();
    }

    [TestMethod]
    public void Descriptor_ToString_NamesTheKeyAndTheDependencies()
    {
        new BusinessModuleDescriptor("sales", ["stock", "parties"]).ToString()
            .Should().Be("sales (depends on parties, stock)");
        new BusinessModuleDescriptor("parties", []).ToString().Should().Be("parties");
    }

    [TestMethod]
    public void Catalog_WithoutAnyBusinessModule_IsEmpty()
    {
        IBusinessModuleCatalog catalog = GetServices().GetRequiredService<IBusinessModuleCatalog>();

        catalog.Modules.Should().BeEmpty();
        catalog.TryGet("sales", out BusinessModuleDescriptor? found).Should().BeFalse();
        found.Should().BeNull();
    }

    [TestMethod]
    public void Catalog_ListsTheDeclaredModules_EachAfterTheModulesItDependsOn()
    {
        IBusinessModuleCatalog catalog = GetServices(builder =>
        {
            builder.RegisterModule(new PlainModule("sales", "stock", "parties"));
            builder.RegisterModule(new PlainModule("accounting", "sales"));
            builder.RegisterModule(new PlainModule("stock", "parties"));
            builder.RegisterModule(new PlainModule("parties"));
            builder.RegisterModule(new PlainModule("archive"));
        }).GetRequiredService<IBusinessModuleCatalog>();

        catalog.Modules.Select(module => module.Key)
            .Should().Equal("archive", "parties", "stock", "sales", "accounting");
    }

    [TestMethod]
    public void Catalog_TryGet_FindsADeclaredModuleByItsKey()
    {
        IBusinessModuleCatalog catalog = GetServices(builder =>
        {
            builder.RegisterModule(new PlainModule("parties"));
            builder.RegisterModule(new PlainModule("sales", "parties"));
        }).GetRequiredService<IBusinessModuleCatalog>();

        catalog.TryGet("sales", out BusinessModuleDescriptor? sales).Should().BeTrue();
        sales.Should().Be(new BusinessModuleDescriptor("sales", ["parties"]));
        catalog.TryGet("Sales", out _).Should().BeFalse();
    }

    [TestMethod]
    public void Catalog_TryGet_NullKey_Throws()
    {
        IBusinessModuleCatalog catalog = GetServices().GetRequiredService<IBusinessModuleCatalog>();

#pragma warning disable CS8625 // WHY: the guard under test is reachable only with the null the annotations forbid.
        Action act = () => catalog.TryGet(null, out _);
#pragma warning restore CS8625

        act.Should().Throw<ArgumentNullException>().WithParameterName("key");
    }

    [TestMethod]
    public void Catalog_IsOneForTheProcess()
    {
        ILifetimeScope container = GetServices(builder => builder.RegisterModule(new PlainModule("sales")))
            .GetRequiredService<ILifetimeScope>();
        using ILifetimeScope unitOfWork = container.BeginLifetimeScope();

        unitOfWork.Resolve<IBusinessModuleCatalog>().Should().BeSameAs(container.Resolve<IBusinessModuleCatalog>());
    }

    [TestMethod]
    public void Build_WithAKeyDeclaredTwice_FailsAndNamesTheKey()
    {
        Action act = () => BuildContainer(builder =>
        {
            builder.RegisterModule(new PlainModule("sales"));
            builder.RegisterModule(new PlainModule("stock"));
            builder.RegisterModule(new PlainModule("sales"));
        }).Dispose();

        act.Should().Throw<InvalidOperationException>().WithMessage("*more than once*sales*");
    }

    [TestMethod]
    public void Build_WithADependencyNobodyDeclares_FailsAndNamesBoth()
    {
        Action act = () => BuildContainer(builder =>
        {
            builder.RegisterModule(new PlainModule("sales", "parties", "stock"));
            builder.RegisterModule(new PlainModule("stock"));
        }).Dispose();

        act.Should().Throw<InvalidOperationException>().WithMessage("*sales depends on parties*")
            .Which.Message.Should().NotContain("depends on stock");
    }

    [TestMethod]
    public void Build_WithModulesThatDependOnEachOtherInACycle_FailsAndNamesThem()
    {
        Action act = () => BuildContainer(builder =>
        {
            builder.RegisterModule(new PlainModule("parties"));
            builder.RegisterModule(new PlainModule("sales", "stock"));
            builder.RegisterModule(new PlainModule("stock", "accounting"));
            builder.RegisterModule(new PlainModule("accounting", "sales", "parties"));
        }).Dispose();

        act.Should().Throw<InvalidOperationException>().WithMessage("*cycle*accounting, sales, stock*")
            .Which.Message.Should().NotContain("parties");
    }

    [TestMethod]
    public void Module_RegisteredWithoutTheCommonModule_StillHasACatalog()
    {
        var builder = new ContainerBuilder();
        builder.RegisterModule(new PlainModule("sales"));
        using IContainer container = builder.Build();

        container.Resolve<IBusinessModuleCatalog>().Modules.Select(module => module.Key).Should().Equal("sales");
    }

    [TestMethod]
    public void Module_Declare_ReceivesItsDescriptorAndTheContainerBuilder()
    {
        var module = new ServiceModule();
        IServiceProvider services = GetServices(builder => builder.RegisterModule(module));

        module.Seen.Should().BeSameAs(module.Descriptor);
        services.GetRequiredService<Greeting>().Text.Should().Be("declared by greetings");
    }

    [TestMethod]
    public void Module_Descriptor_CarriesTheKeyAndTheDependenciesOfTheConstructor()
    {
        var module = new PlainModule("sales", "stock", "parties");

        module.Descriptor.Should().Be(new BusinessModuleDescriptor("sales", ["parties", "stock"]));
    }

    [TestMethod]
    public void Module_WithAnInvalidKey_ThrowsWhenItIsConstructed()
    {
        Action act = () => _ = new PlainModule("Sales");

        act.Should().Throw<ArgumentException>().WithParameterName("key");
    }

    [TestMethod]
    public void Module_DeclaredInTheCallbackOfAChildScope_IsRefused()
    {
        ILifetimeScope container = GetServices(builder => builder.RegisterModule(new PlainModule("parties")))
            .GetRequiredService<ILifetimeScope>();

        Action act = () => container.BeginLifetimeScope(builder => builder.RegisterModule(new PlainModule("sales"))).Dispose();

        act.Should().Throw<InvalidOperationException>().WithMessage("*sales*builder of the container*");
        container.Resolve<IBusinessModuleCatalog>().Modules.Select(module => module.Key).Should().Equal("parties");
    }

    [TestMethod]
    public void Module_DeclaredInTheCallbackOfAChildScopeOfAContainerWithoutModules_IsRefusedToo()
    {
        ILifetimeScope container = GetServices().GetRequiredService<ILifetimeScope>();

        Action act = () => container.BeginLifetimeScope(builder => builder.RegisterModule(new PlainModule("sales"))).Dispose();

        act.Should().Throw<InvalidOperationException>().WithMessage("*sales*builder of the container*");
    }

    private sealed class PlainModule : BusinessModule
    {
        public PlainModule(string key, params string[] dependsOn)
            : base(key, dependsOn)
        {
        }

        protected override void Declare(IBusinessModuleBuilder module)
        {
        }
    }

    private sealed class ServiceModule : BusinessModule
    {
        public ServiceModule()
            : base("greetings")
        {
        }

        public BusinessModuleDescriptor? Seen { get; private set; }

        protected override void Declare(IBusinessModuleBuilder module)
        {
            Seen = module.Descriptor;
            module.ContainerBuilder.RegisterInstance(new Greeting($"declared by {module.Descriptor.Key}"));
        }
    }

    private sealed record Greeting(string Text);
}
