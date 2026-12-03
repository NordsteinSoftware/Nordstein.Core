using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Nordstein.Core.Storage.Internal;

namespace Nordstein.Core.Storage.Tests;

/// <summary>
/// The schema per module under a relational provider: the model passes the provider's validation
/// and the script that creates the database names each module's schema (ADR 0011). Needs no
/// server: the script is generated, never run.
/// </summary>
[TestClass]
public sealed class ModuleBoundaryRelationalTests
{
    [TestMethod]
    public void CreateScript_OfAProductWithModules_PlacesEveryTableInTheSchemaOfItsModule()
    {
        string script = CreateScript(
            [
                new ModuleStorage("parties", null, [typeof(PartyRow), typeof(TeamRow), typeof(MemberRow)]),
                new ModuleStorage(
                    "sales",
                    null,
                    [typeof(OrderRow), typeof(OrderLineRow), typeof(RushOrderRow), typeof(ParcelRow)]),
            ],
            builder =>
            {
                builder.Entity<PartyRow>();
                builder.Entity<TeamRow>().HasMany(team => team.Members).WithMany(member => member.Teams);
                builder.Entity<OrderRow>();
                builder.Entity<RushOrderRow>().HasBaseType<OrderRow>();
                builder.Entity<OrderLineRow>().HasOne(line => line.Order).WithMany().HasForeignKey(line => line.OrderId);
                builder.Entity<ParcelRow>(parcel =>
                {
                    parcel.OwnsOne(row => row.Delivery);
                    parcel.OwnsMany(row => row.Notes, notes => notes.ToTable("ParcelNotes"));
                });
                builder.Entity<LooseRow>();
            });

        script.Should().MatchRegex("""CREATE SCHEMA "?parties"?""");
        script.Should().MatchRegex("""CREATE SCHEMA "?sales"?""");
        script.Should().MatchRegex("""CREATE TABLE "?parties"?\."PartyRow" """);
        script.Should().MatchRegex("""CREATE TABLE "?parties"?\."TeamRow" """);
        script.Should().MatchRegex("""CREATE TABLE "?parties"?\."MemberRowTeamRow" """);
        script.Should().MatchRegex("""CREATE TABLE "?sales"?\."OrderRow" """);
        script.Should().MatchRegex("""CREATE TABLE "?sales"?\."OrderLineRow" """);
        script.Should().MatchRegex("""CREATE TABLE "?sales"?\."ParcelRow" """);
        script.Should().MatchRegex("""CREATE TABLE "?sales"?\."ParcelNotes" """);
        script.Should().MatchRegex("""REFERENCES "?sales"?\."OrderRow" """);
        script.Should().Contain("""CREATE TABLE "LooseRow" """);
        script.Should().NotContain("RushOrderRow", "a hierarchy in one table has one table");
    }

    [TestMethod]
    public void CreateScript_OfAProductWithoutModules_NamesNoSchema()
    {
        string script = CreateScript([], builder =>
        {
            builder.Entity<PartyRow>();
            builder.Entity<OrderRow>().HasOne<PartyRow>().WithMany().HasForeignKey(order => order.PartyId);
        });

        script.Should().NotContain("CREATE SCHEMA");
        script.Should().Contain("""CREATE TABLE "PartyRow" """);
        script.Should().Contain("""REFERENCES "PartyRow" """);
    }

    private static string CreateScript(IEnumerable<ModuleStorage> modules, Action<ModelBuilder> configure)
    {
        // The host is never contacted: the script is generated from the model alone. No shared
        // service provider, because each test builds another model for the same context type.
        DbContextOptions<RelationalBoundaryContext> options = new DbContextOptionsBuilder<RelationalBoundaryContext>()
            .UseNpgsql("Host=never-contacted.invalid;Database=never-contacted")
            .EnableServiceProviderCaching(false)
            .Options;
        using var context = new RelationalBoundaryContext(
            [new DelegateConfiguration(configure), new ModuleBoundaryPolicy(modules)], options);
        return context.Database.GenerateCreateScript();
    }

    private sealed class RelationalBoundaryContext : NordsteinDbContext
    {
        public RelationalBoundaryContext(
            IEnumerable<IModelConfiguration> configurations, DbContextOptions<RelationalBoundaryContext> options)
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
