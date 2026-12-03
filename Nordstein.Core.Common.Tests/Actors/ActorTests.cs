using AwesomeAssertions;
using Nordstein.Core.Common.Actors;

namespace Nordstein.Core.Common.Tests.Actors;

[TestClass]
public sealed class ActorTests
{
    private static readonly Guid SystemId = new("00000000-0000-0000-0000-000000000001");

    [TestMethod]
    public void System_HasTheFixedIdAndTheSystemKind()
    {
        Actor.System.Id.Should().Be(SystemId);
        Actor.System.Kind.Should().Be(ActorKind.System);
    }

    [TestMethod]
    public void System_ReadTwice_IsTheSameInstance()
    {
        Actor.System.Should().BeSameAs(Actor.System);
    }

    [TestMethod]
    public void System_Id_CarriesNoUuidVersion_SoNoGeneratedIdCanEqualIt()
    {
        Actor.System.Id.Version.Should().Be(0);
        Guid.NewGuid().Version.Should().Be(4);
        Guid.CreateVersion7().Version.Should().Be(7);
    }

    [TestMethod]
    [DataRow(ActorKind.User)]
    [DataRow(ActorKind.Service)]
    public void Constructor_UserOrService_KeepsIdAndKind(ActorKind kind)
    {
        Guid id = Guid.CreateVersion7();

        var actor = new Actor(id, kind);

        actor.Id.Should().Be(id);
        actor.Kind.Should().Be(kind);
    }

    [TestMethod]
    public void Constructor_SystemKindWithTheSystemId_EqualsSystem()
    {
        new Actor(SystemId, ActorKind.System).Should().Be(Actor.System);
    }

    [TestMethod]
    [DataRow(ActorKind.System)]
    [DataRow(ActorKind.User)]
    [DataRow(ActorKind.Service)]
    public void Constructor_EmptyId_Throws(ActorKind kind)
    {
        Action act = () => _ = new Actor(Guid.Empty, kind);

        act.Should().Throw<ArgumentException>().WithParameterName("id");
    }

    [TestMethod]
    public void Constructor_SystemKindWithAnotherId_Throws()
    {
        Action act = () => _ = new Actor(Guid.CreateVersion7(), ActorKind.System);

        act.Should().Throw<ArgumentException>().WithParameterName("id");
    }

    [TestMethod]
    [DataRow(ActorKind.User)]
    [DataRow(ActorKind.Service)]
    public void Constructor_OtherKindWithTheSystemId_Throws(ActorKind kind)
    {
        Action act = () => _ = new Actor(SystemId, kind);

        act.Should().Throw<ArgumentException>().WithParameterName("id");
    }

    [TestMethod]
    [DataRow(-1)]
    [DataRow(3)]
    public void Constructor_UndefinedKind_Throws(int kind)
    {
        Action act = () => _ = new Actor(Guid.CreateVersion7(), (ActorKind)kind);

        act.Should().Throw<ArgumentOutOfRangeException>().WithParameterName("kind");
    }

    [TestMethod]
    public void Equals_SameIdAndKind_AreEqual()
    {
        Guid id = Guid.CreateVersion7();

        var first = new Actor(id, ActorKind.User);
        var second = new Actor(id, ActorKind.User);

        first.Should().Be(second);
        first.GetHashCode().Should().Be(second.GetHashCode());
    }

    [TestMethod]
    public void Equals_SameIdOtherKind_AreNotEqual()
    {
        Guid id = Guid.CreateVersion7();

        new Actor(id, ActorKind.User).Should().NotBe(new Actor(id, ActorKind.Service));
    }

    [TestMethod]
    public void Equals_OtherId_AreNotEqual()
    {
        new Actor(Guid.CreateVersion7(), ActorKind.User)
            .Should().NotBe(new Actor(Guid.CreateVersion7(), ActorKind.User));
    }
}
