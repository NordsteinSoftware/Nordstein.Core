using System.Net;
using Docker.DotNet;

namespace Nordstein.Core.Testing.Postgres.Tests.Internal;

/// <summary>
/// Errors of the Docker API as a rootless Docker reports them.
/// </summary>
internal static class DockerErrors
{
    public static DockerApiException PortTaken()
        => new(
            HttpStatusCode.InternalServerError,
            """{"message":"driver failed programming external connectivity on endpoint x: error while calling RootlessKit PortManager.AddPort(): listen tcp4 127.0.0.1:36072: bind: address already in use"}""");
}
