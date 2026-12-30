using System.Net;
using AwesomeAssertions;
using Docker.DotNet;
using Nordstein.Core.Testing.Postgres.Internal;
using Nordstein.Core.Testing.Postgres.Tests.Internal;

namespace Nordstein.Core.Testing.Postgres.Tests;

[TestClass]
public sealed class ContainerStartTests
{
    public required TestContext TestContext { get; init; }

    private CancellationToken CancellationToken => TestContext.CancellationTokenSource.Token;

    [TestMethod]
    public async Task Start_NoCollision_ReturnsTheOnlyContainerUndisposed()
    {
        var built = new List<FakeContainer>();

        FakeContainer started = await ContainerStart.StartAsync(() => Add(built), (_, _) => Task.CompletedTask, CancellationToken);

        built.Should().ContainSingle().Which.Should().BeSameAs(started);
        started.Disposals.Should().Be(0);
    }

    [TestMethod]
    [DataRow(1)]
    [DataRow(2)]
    public async Task Start_PortTakenThenFree_ReturnsAFreshContainerAndDisposesTheFailedOnes(int collisions)
    {
        var built = new List<FakeContainer>();

        FakeContainer started = await ContainerStart.StartAsync(
            () => Add(built),
            (_, _) => built.Count <= collisions ? Task.FromException(DockerErrors.PortTaken()) : Task.CompletedTask,
            CancellationToken);

        built.Should().HaveCount(collisions + 1);
        started.Should().BeSameAs(built[^1]);
        started.Disposals.Should().Be(0);
        built.SkipLast(1).Should().OnlyContain(container => container.Disposals == 1);
    }

    [TestMethod]
    public async Task Start_PortTakenEveryTime_ThrowsTheThirdCollisionAndDisposesAll()
    {
        var built = new List<FakeContainer>();
        var errors = new List<DockerApiException>();

        Func<Task> act = () => ContainerStart.StartAsync(
            () => Add(built),
            (_, _) =>
            {
                DockerApiException error = DockerErrors.PortTaken();
                errors.Add(error);
                return Task.FromException(error);
            },
            CancellationToken);

        (await act.Should().ThrowAsync<DockerApiException>()).Which.Should().BeSameAs(errors[^1]);
        built.Should().HaveCount(3);
        built.Should().OnlyContain(container => container.Disposals == 1);
    }

    [TestMethod]
    public async Task Start_OtherDockerError_ThrowsAtOnceAndDisposes()
        => await ShouldNotRetryAsync(new DockerApiException(HttpStatusCode.InternalServerError, "no space left on device"));

    [TestMethod]
    public async Task Start_SameTextFromAnotherException_ThrowsAtOnceAndDisposes()
        => await ShouldNotRetryAsync(new InvalidOperationException("address already in use"));

    [TestMethod]
    public async Task Start_TimedOut_ThrowsAtOnceAndDisposes()
        => await ShouldNotRetryAsync(new OperationCanceledException());

    [TestMethod]
    public async Task Start_DisposeFailsToo_StillReportsTheStartError()
    {
        var error = new DockerApiException(HttpStatusCode.InternalServerError, "no space left on device");

        Func<Task> act = () => ContainerStart.StartAsync(
            () => new FakeContainer(new InvalidOperationException("dispose failed")),
            (_, _) => Task.FromException(error),
            CancellationToken);

        (await act.Should().ThrowAsync<DockerApiException>()).Which.Should().BeSameAs(error);
    }

    [TestMethod]
    public async Task Start_BuildFails_ThrowsItWithoutRetry()
    {
        int builds = 0;

        Func<Task> act = () => ContainerStart.StartAsync<FakeContainer>(
            () =>
            {
                builds++;
                throw new InvalidOperationException("no runtime");
            },
            (_, _) => Task.CompletedTask,
            CancellationToken);

        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("no runtime");
        builds.Should().Be(1);
    }

    [TestMethod]
    public async Task Start_PassesTheTokenToEveryAttempt()
    {
        using var source = new CancellationTokenSource();
        var tokens = new List<CancellationToken>();

        await ContainerStart.StartAsync(
            () => new FakeContainer(),
            (_, token) =>
            {
                tokens.Add(token);
                return tokens.Count == 1 ? Task.FromException(DockerErrors.PortTaken()) : Task.CompletedTask;
            },
            source.Token);

        tokens.Should().Equal(source.Token, source.Token);
    }

    private async Task ShouldNotRetryAsync(Exception error)
    {
        var built = new List<FakeContainer>();

        Func<Task> act = () => ContainerStart.StartAsync(() => Add(built), (_, _) => Task.FromException(error), CancellationToken);

        (await act.Should().ThrowAsync<Exception>()).Which.Should().BeSameAs(error);
        built.Should().ContainSingle().Which.Disposals.Should().Be(1);
    }

    private static FakeContainer Add(List<FakeContainer> built)
    {
        var container = new FakeContainer();
        built.Add(container);
        return container;
    }

    private sealed class FakeContainer(Exception? disposeError = null) : IAsyncDisposable
    {
        public int Disposals { get; private set; }

        public ValueTask DisposeAsync()
        {
            Disposals++;
            return disposeError is null ? ValueTask.CompletedTask : ValueTask.FromException(disposeError);
        }
    }
}
