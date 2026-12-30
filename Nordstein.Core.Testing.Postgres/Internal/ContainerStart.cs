using Docker.DotNet;

namespace Nordstein.Core.Testing.Postgres.Internal;

/// <summary>
/// Starts a container, with a fresh one when the host port Docker picked was taken. Rootless Docker
/// picks a free host port, but RootlessKit binds it only later, so any connection or container on
/// the host can take it in between.
/// </summary>
internal static class ContainerStart
{
    /// <summary>
    /// How many containers are tried in all before a port collision is reported.
    /// </summary>
    private const int MaxAttempts = 3;

    /// <summary>
    /// Builds and starts a container. A port collision, also one of the helper container that
    /// Testcontainers starts first, gets a fresh container, at most <see cref="MaxAttempts"/> in
    /// all; any other error, and the last collision, is thrown. Every container that failed to
    /// start is disposed.
    /// </summary>
    public static async Task<TContainer> StartAsync<TContainer>(
        Func<TContainer> build,
        Func<TContainer, CancellationToken, Task> start,
        CancellationToken cancellationToken)
        where TContainer : IAsyncDisposable
    {
        for (int attempt = 1; ; attempt++)
        {
            TContainer container = build();

            try
            {
                await start(container, cancellationToken).ConfigureAwait(false);
                return container;
            }
            catch (Exception exception)
            {
                // A failing cleanup must not hide why the start failed.
                await container.DisposeAsync().AsTask().ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);

                if (attempt == MaxAttempts || !IsPortCollision(exception))
                {
                    throw;
                }
            }
        }
    }

    private static bool IsPortCollision(Exception exception)
        => exception is DockerApiException && exception.Message.Contains("address already in use", StringComparison.Ordinal);
}
