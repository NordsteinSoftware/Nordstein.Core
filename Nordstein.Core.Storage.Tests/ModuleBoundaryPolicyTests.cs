using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Nordstein.Core.Storage.Internal;

namespace Nordstein.Core.Storage.Tests;

/// <summary>
/// What the model of a product with business modules must look like: a module's tables and views
/// live in the schema named by its key, and no foreign key crosses a module's boundary (ADR 0011).
/// </summary>
[TestClass]
public sealed class ModuleBoundaryPolicyTests
{
    [TestMethod]
    public void Schema_OfAModulesTable_IsTheModulesKey()
    {
        IModel model = Build(Modules(), builder =>
        {
            builder.Entity<PartyRow>().ToTable("Parties");
            builder.Entity<OrderRow>();
        });

        model.FindEntityType(typeof(PartyRow))?.GetSchema().Should().Be("parties");
        model.FindEntityType(typeof(OrderRow))?.GetSchema().Should().Be("sales");
    }

    [TestMethod]
    public void Schema_OfATableOutsideEveryModule_IsLeftAlone()
    {
        IModel model = Build(Modules(), builder =>
        {
            builder.Entity<PartyRow>();
            builder.Entity<LooseRow>();
            builder.Entity<OtherLooseRow>().ToTable("Loose", "reporting");
        });

        model.FindEntityType(typeof(LooseRow))?.GetSchema().Should().BeNull();
        model.FindEntityType(typeof(OtherLooseRow))?.GetSchema().Should().Be("reporting");
    }

    [TestMethod]
    public void Schema_SetToAnotherName_IsRefused()
    {
        Action act = () => Build(Modules(), builder => builder.Entity<PartyRow>().ToTable("Parties", "crm"));

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*PartyRow*business module 'parties'*schema 'crm'*");
    }

    [TestMethod]
    public void Schema_SetToTheModulesKeyByTheConfiguration_IsAccepted()
    {
        IModel model = Build(Modules(), builder => builder.Entity<PartyRow>().ToTable("Parties", "parties"));

        model.FindEntityType(typeof(PartyRow))?.GetSchema().Should().Be("parties");
    }

    [TestMethod]
    public void Schema_OfAnOwnedTypesOwnTable_IsTheOwnersModule()
    {
        IModel model = Build(Modules(), builder =>
            builder.Entity<ParcelRow>(parcel =>
            {
                parcel.Ignore(row => row.Delivery);
                parcel.OwnsMany(row => row.Notes, notes => notes.ToTable("ParcelNotes"));
            }));

        IEntityType notes = model.GetEntityTypes().Single(type => type.ClrType == typeof(NoteValue));
        notes.GetTableName().Should().Be("ParcelNotes");
        notes.GetSchema().Should().Be("sales");
    }

    [TestMethod]
    public void Schema_OfAnOwnedTypeInTheOwnersTable_IsTheOwnersModule()
    {
        IModel model = Build(Modules(), builder =>
            builder.Entity<ParcelRow>(parcel =>
            {
                parcel.Ignore(row => row.Notes);
                parcel.OwnsOne(row => row.Delivery);
            }));

        IEntityType delivery = model.GetEntityTypes().Single(type => type.ClrType == typeof(DeliveryValue));
        delivery.GetSchema().Should().Be("sales");
        delivery.GetTableName().Should().Be(model.FindEntityType(typeof(ParcelRow))?.GetTableName());
    }

    [TestMethod]
    public void Schema_OfAHierarchyInOneTable_IsTheModulesKeyForEveryType()
    {
        IModel model = Build(Modules(), builder =>
        {
            builder.Entity<OrderRow>();
            builder.Entity<RushOrderRow>().HasBaseType<OrderRow>();
        });

        model.FindEntityType(typeof(OrderRow))?.GetSchema().Should().Be("sales");
        model.FindEntityType(typeof(RushOrderRow))?.GetSchema().Should().Be("sales");
        model.FindEntityType(typeof(RushOrderRow))?.GetTableName()
            .Should().Be(model.FindEntityType(typeof(OrderRow))?.GetTableName());
    }

    [TestMethod]
    public void Schema_OfAHierarchyWithATablePerType_IsTheModulesKeyForEveryTable()
    {
        IModel model = Build(Modules(), builder =>
        {
            builder.Entity<OrderRow>().UseTptMappingStrategy();
            builder.Entity<ArchivedOrderRow>().HasBaseType<OrderRow>().ToTable("ArchivedOrders");
        });

        model.FindEntityType(typeof(ArchivedOrderRow))?.GetTableName().Should().Be("ArchivedOrders");
        model.FindEntityType(typeof(ArchivedOrderRow))?.GetSchema().Should().Be("sales");
    }

    [TestMethod]
    public void Schema_OfAModulesView_IsTheModulesKey()
    {
        IModel model = Build(Modules(), builder => builder.Entity<PartyRow>().HasNoKey().ToView("PartyOverview"));

        IEntityType? party = model.FindEntityType(typeof(PartyRow));
        party?.GetViewSchema().Should().Be("parties");
        party?.GetSchema().Should().BeNull("a type that is mapped to a view only has no table to place");
    }

    [TestMethod]
    public void Schema_OfAModulesViewSetToAnotherName_IsRefused()
    {
        Action act = () => Build(Modules(), builder =>
            builder.Entity<PartyRow>().HasNoKey().ToView("PartyOverview", "crm"));

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*PartyRow*business module 'parties'*schema 'crm'*");
    }

    [TestMethod]
    public void ForeignKey_InsideOneModule_IsAccepted()
    {
        IModel model = Build(Modules(), builder =>
        {
            builder.Entity<PartyRow>();
            builder.Entity<OrderRow>();
            builder.Entity<OrderLineRow>().HasOne(line => line.Order).WithMany().HasForeignKey(line => line.OrderId);
        });

        model.FindEntityType(typeof(OrderLineRow))?.GetForeignKeys().Should().ContainSingle();
    }

    [TestMethod]
    public void AnIdOfAnotherModulesRecord_WithoutAForeignKey_IsAccepted()
    {
        IModel model = Build(Modules(), builder =>
        {
            builder.Entity<PartyRow>();
            builder.Entity<OrderRow>().Property(order => order.PartyId);
        });

        model.FindEntityType(typeof(OrderRow))?.GetForeignKeys().Should().BeEmpty();
    }

    [TestMethod]
    public void ForeignKey_FromOneModuleToAnother_IsRefused()
    {
        Action act = () => Build(Modules(), builder =>
        {
            builder.Entity<PartyRow>();
            builder.Entity<OrderRow>().HasOne<PartyRow>().WithMany().HasForeignKey(order => order.PartyId);
        });

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*OrderRow*business module 'sales'*PartyRow*business module 'parties'*");
    }

    [TestMethod]
    public void ForeignKey_FromAModuleToATableOutsideEveryModule_IsRefused()
    {
        Action act = () => Build(Modules(), builder =>
        {
            builder.Entity<LooseRow>();
            builder.Entity<OrderRow>().HasOne<LooseRow>().WithMany().HasForeignKey(order => order.PartyId);
        });

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*OrderRow*business module 'sales'*LooseRow*no business module*");
    }

    [TestMethod]
    public void ForeignKey_FromOutsideEveryModuleIntoAModule_IsRefused()
    {
        Action act = () => Build(Modules(), builder =>
        {
            builder.Entity<PartyRow>();
            builder.Entity<LooseRow>().HasOne<PartyRow>().WithMany().HasForeignKey(loose => loose.PartyId);
        });

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*LooseRow*no business module*PartyRow*business module 'parties'*");
    }

    [TestMethod]
    public void ForeignKey_BetweenTablesOutsideEveryModule_IsAccepted()
    {
        IModel model = Build(Modules(), builder =>
        {
            builder.Entity<LooseRow>();
            builder.Entity<OtherLooseRow>().HasOne<LooseRow>().WithMany().HasForeignKey(other => other.LooseId);
        });

        model.FindEntityType(typeof(OtherLooseRow))?.GetForeignKeys().Should().ContainSingle();
    }

    [TestMethod]
    public void JoinTable_BetweenTwoEntitiesOfOneModule_BelongsToThatModule()
    {
        IModel model = Build(Modules(), builder =>
            builder.Entity<TeamRow>().HasMany(team => team.Members).WithMany(member => member.Teams));

        IEntityType join = model.GetEntityTypes().Single(type => type.HasSharedClrType);
        join.GetSchema().Should().Be("parties");
    }

    [TestMethod]
    public void JoinTable_AcrossTwoModules_IsRefused()
    {
        Action act = () => Build(Modules(), builder =>
            builder.Entity<CampaignRow>().HasMany(campaign => campaign.Teams).WithMany());

        act.Should().Throw<InvalidOperationException>().WithMessage("*foreign key*module boundary*");
    }

    [TestMethod]
    public void TypeWithoutAClrTypeThatRefersToItself_BelongsToNoModuleAndIsAccepted()
    {
        IModel model = Build(Modules(), builder =>
        {
            builder.Entity<PartyRow>();
            builder.SharedTypeEntity<Dictionary<string, object>>("Node", node =>
            {
                node.Property<Guid>("Id");
                node.Property<Guid?>("ParentId");
                node.HasKey("Id");
                node.HasOne("Node", null).WithMany().HasForeignKey("ParentId");
            });
        });

        IEntityType node = model.GetEntityTypes().Single(type => type.HasSharedClrType);
        node.GetSchema().Should().BeNull();
        node.GetForeignKeys().Should().ContainSingle();
    }

    [TestMethod]
    public void Membership_OfATypeTheModuleDidNotList_FollowsTheModulesStorageAssembly()
    {
        ModuleStorage[] modules = [new ModuleStorage("fixtures", typeof(LooseRow).Assembly, [])];

        IModel model = Build(modules, builder => builder.Entity<LooseRow>());

        model.FindEntityType(typeof(LooseRow))?.GetSchema().Should().Be("fixtures");
    }

    [TestMethod]
    public void Membership_OfAListedType_WinsOverAnotherModulesAssembly()
    {
        ModuleStorage[] modules =
        [
            new ModuleStorage("fixtures", typeof(LooseRow).Assembly, []),
            new ModuleStorage("parties", null, [typeof(PartyRow), typeof(TeamRow), typeof(MemberRow)]),
        ];

        IModel model = Build(modules, builder =>
        {
            builder.Entity<LooseRow>();
            builder.Entity<PartyRow>();
        });

        model.FindEntityType(typeof(PartyRow))?.GetSchema().Should().Be("parties");
        model.FindEntityType(typeof(LooseRow))?.GetSchema().Should().Be("fixtures");
    }

    [TestMethod]
    public void Membership_OfAnOwnedType_IsTheOwnersModuleWhereverTheTypeIsDeclared()
    {
        // The value type is declared in the storage assembly of one module and owned by a row of
        // another: it is stored in the owner's table, so it belongs to the owner's module.
        ModuleStorage[] modules =
        [
            new ModuleStorage("fixtures", typeof(DeliveryValue).Assembly, []),
            new ModuleStorage("sales", null, [typeof(ParcelRow)]),
        ];

        IModel model = Build(modules, builder =>
            builder.Entity<ParcelRow>(parcel =>
            {
                parcel.Ignore(row => row.Notes);
                parcel.OwnsOne(row => row.Delivery);
            }));

        model.GetEntityTypes().Single(type => type.ClrType == typeof(DeliveryValue)).GetSchema().Should().Be("sales");
    }

    [TestMethod]
    public void Membership_OfADerivedTypeTheModuleDidNotList_IsItsBaseTypesModule()
    {
        ModuleStorage[] modules = [new ModuleStorage("sales", null, [typeof(OrderRow), typeof(OrderLineRow)])];

        IModel model = Build(modules, builder =>
        {
            builder.Entity<OrderLineRow>().HasOne(line => line.Order).WithMany().HasForeignKey(line => line.OrderId);
            builder.Entity<RushOrderRow>().HasBaseType<OrderRow>()
                .HasOne<OrderLineRow>().WithMany().HasForeignKey(rush => rush.FirstLineId);
        });

        model.FindEntityType(typeof(RushOrderRow))?.GetDeclaredForeignKeys().Should().ContainSingle();
    }

    [TestMethod]
    public void Hierarchy_ThatCrossesAModuleBoundary_IsRefused()
    {
        ModuleStorage[] modules =
        [
            new ModuleStorage("sales", null, [typeof(OrderRow)]),
            new ModuleStorage("archive", null, [typeof(ArchivedOrderRow)]),
        ];

        Action act = () => Build(modules, builder => builder.Entity<ArchivedOrderRow>().HasBaseType<OrderRow>());

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*ArchivedOrderRow*business module 'archive'*derives from OrderRow*business module 'sales'*");
    }

    [TestMethod]
    public void Policy_WithoutAnyModule_ChangesNothing()
    {
        IModel model = Build([], builder =>
        {
            builder.Entity<PartyRow>();
            builder.Entity<OrderRow>().HasOne<PartyRow>().WithMany().HasForeignKey(order => order.PartyId);
        });

        model.FindEntityType(typeof(PartyRow))?.GetSchema().Should().BeNull();
        model.FindEntityType(typeof(OrderRow))?.GetForeignKeys().Should().ContainSingle();
    }

    [TestMethod]
    public void Policy_RegisteredBeforeTheConfigurations_StillSeesTheWholeModel()
    {
        var policy = new ModuleBoundaryPolicy(Modules());
        var configuration = new DelegateConfiguration(builder => builder.Entity<PartyRow>());
        using var context = new BoundaryContext([policy, configuration], Options());

        context.Model.FindEntityType(typeof(PartyRow))?.GetSchema().Should().Be("parties");
    }

    [TestMethod]
    public void Policy_NullModules_Throws()
    {
#pragma warning disable CS8625 // WHY: the guard under test is reachable only with the null the annotations forbid.
        Action act = () => _ = new ModuleBoundaryPolicy(null);
#pragma warning restore CS8625

        act.Should().Throw<ArgumentNullException>().WithParameterName("modules");
    }

    private static ModuleStorage[] Modules()
        =>
        [
            new ModuleStorage("parties", null, [typeof(PartyRow), typeof(TeamRow), typeof(MemberRow)]),
            new ModuleStorage(
                "sales",
                null,
                [
                    typeof(OrderRow), typeof(OrderLineRow), typeof(RushOrderRow), typeof(ArchivedOrderRow),
                    typeof(ParcelRow), typeof(CampaignRow),
                ]),
        ];

    private static IModel Build(IEnumerable<ModuleStorage> modules, Action<ModelBuilder> configure)
    {
        using var context = new BoundaryContext(
            [new DelegateConfiguration(configure), new ModuleBoundaryPolicy(modules)], Options());
        return context.Model;
    }

    // No shared service provider: the provider caches one model per context type in it, and every
    // test here builds another model for the same context type.
    private static DbContextOptions<BoundaryContext> Options()
        => new DbContextOptionsBuilder<BoundaryContext>()
            .UseInMemoryDatabase("core-storage-module-boundary-" + Guid.NewGuid())
            .EnableServiceProviderCaching(false)
            .Options;

    private sealed class BoundaryContext : NordsteinDbContext
    {
        public BoundaryContext(IEnumerable<IModelConfiguration> configurations, DbContextOptions<BoundaryContext> options)
            : base(configurations, options)
        {
        }
    }

    private sealed class DelegateConfiguration : IModelConfiguration
    {
        private readonly Action<ModelBuilder> configure;

        public DelegateConfiguration(Action<ModelBuilder> configure)
        {
            this.configure = configure;
        }

        public void CreateModel(ModelBuilder builder) => configure(builder);
    }
}

// Rows of two business modules and of none, as plain classes: they are not stored entities of the
// test assembly, so the storage discovery of the other tests does not see them.
internal sealed class PartyRow
{
    public Guid Id { get; set; }
}

internal sealed class TeamRow
{
    public Guid Id { get; set; }

    public List<MemberRow> Members { get; set; } = [];
}

internal sealed class MemberRow
{
    public Guid Id { get; set; }

    public List<TeamRow> Teams { get; set; } = [];
}

internal class OrderRow
{
    public Guid Id { get; set; }

    public Guid PartyId { get; set; }
}

internal sealed class RushOrderRow : OrderRow
{
    public int Hours { get; set; }

    public Guid? FirstLineId { get; set; }
}

internal sealed class ArchivedOrderRow : OrderRow
{
    public string? Reason { get; set; }
}

internal sealed class OrderLineRow
{
    public Guid Id { get; set; }

    public Guid OrderId { get; set; }

    public OrderRow? Order { get; set; }
}

internal sealed class ParcelRow
{
    public Guid Id { get; set; }

    public DeliveryValue? Delivery { get; set; }

    public List<NoteValue> Notes { get; set; } = [];
}

internal sealed class CampaignRow
{
    public Guid Id { get; set; }

    public List<TeamRow> Teams { get; set; } = [];
}

internal sealed class DeliveryValue
{
    public string? Street { get; set; }
}

internal sealed class NoteValue
{
    public string? Text { get; set; }
}

internal sealed class LooseRow
{
    public Guid Id { get; set; }

    public Guid PartyId { get; set; }
}

internal sealed class OtherLooseRow
{
    public Guid Id { get; set; }

    public Guid LooseId { get; set; }
}
