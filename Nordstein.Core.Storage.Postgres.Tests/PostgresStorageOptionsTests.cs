using AwesomeAssertions;

namespace Nordstein.Core.Storage.Postgres.Tests;

[TestClass]
public sealed class PostgresStorageOptionsTests
{
    private const string WithPassword = "Host=db.example.invalid;Database=ledger;Username=app;Password=s3cret-value";

    [TestMethod]
    public void ToString_PrintsNoPartOfTheConnectionString()
    {
        var options = new PostgresStorageOptions { ConnectionString = WithPassword };

        string printed = options.ToString();

        printed.Should().Be("PostgresStorageOptions { ConnectionString = (not shown) }");
    }

    [TestMethod]
    public void Interpolation_AsALogLineWouldDo_PrintsNoPartOfTheConnectionString()
    {
        var options = new PostgresStorageOptions { ConnectionString = WithPassword };

        string line = $"Starting with {options}";

        line.Should().NotContain("s3cret-value").And.NotContain("db.example.invalid");
    }

    [TestMethod]
    public void Equality_IsByTheConnectionString()
    {
        var one = new PostgresStorageOptions { ConnectionString = WithPassword };
        var same = new PostgresStorageOptions { ConnectionString = WithPassword };
        PostgresStorageOptions other = one with { ConnectionString = "Host=elsewhere.example.invalid" };

        one.Should().Be(same);
        one.GetHashCode().Should().Be(same.GetHashCode());
        one.Should().NotBe(other);
        other.ConnectionString.Should().Be("Host=elsewhere.example.invalid");
    }
}
