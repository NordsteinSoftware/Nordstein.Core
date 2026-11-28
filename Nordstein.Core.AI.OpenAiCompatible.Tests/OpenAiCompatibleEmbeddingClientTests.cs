using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Autofac;
using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Nordstein.Core.AI.Clients;
using Nordstein.Core.AI.Embeddings;
using Nordstein.Core.AI.OpenAiCompatible.Tests.Internal;
using Nordstein.Core.Testing;
using Nordstein.Core.Testing.Http;
using Nordstein.Core.Testing.Time;

namespace Nordstein.Core.AI.OpenAiCompatible.Tests;

[TestClass]
public sealed class OpenAiCompatibleEmbeddingClientTests : BaseTest<Module>
{
    private const string Key = "secret-key-value";
    private const string TwoVectors = """{"data":[{"index":1,"embedding":[0,1]},{"index":0,"embedding":[1,0]}]}""";

    private static readonly OpenAiCompatibleEmbeddingOptions Options = new()
    {
        BaseUrl = new Uri("https://api.example.com/v1/"),
        ApiKey = Key,
        Model = "example-embed-1",
        Dimension = 2,
    };

    [TestMethod]
    public async Task Embed_TwoInputs_PostsTheWireFormatAndOrdersByIndex()
    {
        using var handler = new ScriptedHttpMessageHandler().Respond(HttpStatusCode.OK, TwoVectors);
        IEmbeddingClient client = Client(handler, Options);

        IReadOnlyList<ReadOnlyMemory<float>> vectors = await client.EmbedAsync(["first", "second"], CancellationToken);

        vectors.Select(vector => vector.ToArray()).Should().BeEquivalentTo([new[] { 1f, 0f }, new[] { 0f, 1f }], options => options.WithStrictOrdering());
        RecordedHttpRequest request = handler.Requests.Should().ContainSingle().Which;
        request.Method.Should().Be(HttpMethod.Post);
        request.RequestUri.Should().Be(new Uri("https://api.example.com/v1/embeddings"));
        request.Headers["Authorization"].Should().Equal($"Bearer {Key}");
        using JsonDocument body = JsonDocument.Parse(request.ContentText);
        body.RootElement.GetProperty("model").GetString().Should().Be("example-embed-1");
        body.RootElement.TryGetProperty("encoding_format", out _).Should().BeFalse();
        body.RootElement.GetProperty("input").EnumerateArray().Select(input => input.GetString()).Should().Equal("first", "second");
        body.RootElement.TryGetProperty("dimensions", out _).Should().BeFalse();
        client.ModelId.Should().Be("example-embed-1");
        client.Dimension.Should().Be(2);
    }

    [TestMethod]
    public async Task Embed_SendDimensionAndNoKey_SendsDimensionsAndNoAuthorization()
    {
        using var handler = new ScriptedHttpMessageHandler().Respond(HttpStatusCode.OK, """{"data":[{"index":0,"embedding":[1,0]}]}""");
        IEmbeddingClient client = Client(handler, Options with { SendDimension = true, ApiKey = "" });

        await client.EmbedAsync(["only"], CancellationToken);

        RecordedHttpRequest request = handler.Requests.Should().ContainSingle().Which;
        request.Headers.Should().NotContainKey("Authorization");
        using JsonDocument body = JsonDocument.Parse(request.ContentText);
        body.RootElement.GetProperty("dimensions").GetInt32().Should().Be(2);
    }

    [TestMethod]
    public async Task Embed_TruncateToDimensionAndALongerReply_KeepsThePrefixAtUnitLength()
    {
        using var handler = new ScriptedHttpMessageHandler()
            .Respond(HttpStatusCode.OK, """{"data":[{"index":0,"embedding":[3,4,12]},{"index":1,"embedding":[0,-2,5,7]}]}""");
        IEmbeddingClient client = Client(handler, Options with { TruncateToDimension = true });

        IReadOnlyList<ReadOnlyMemory<float>> vectors = await client.EmbedAsync(["first", "second"], CancellationToken);

        vectors.Should().HaveCount(2);
        vectors[0].ToArray().Should().Equal(0.6f, 0.8f);
        vectors[1].ToArray().Should().Equal(0f, -1f);
        client.Dimension.Should().Be(2);
        using JsonDocument body = JsonDocument.Parse(handler.Requests.Should().ContainSingle().Which.ContentText);
        body.RootElement.TryGetProperty("dimensions", out _).Should().BeFalse();
    }

    [TestMethod]
    public async Task Embed_TruncateToDimensionAndAReplyOfTheDimension_ReturnsItAsSent()
    {
        using var handler = new ScriptedHttpMessageHandler().Respond(HttpStatusCode.OK, """{"data":[{"index":0,"embedding":[3,4]}]}""");
        IEmbeddingClient client = Client(handler, Options with { TruncateToDimension = true });

        IReadOnlyList<ReadOnlyMemory<float>> vectors = await client.EmbedAsync(["only"], CancellationToken);

        vectors.Should().ContainSingle().Which.ToArray().Should().Equal(3f, 4f);
    }

    [TestMethod]
    public async Task Embed_TruncateToDimensionAndComponentsNearTheFloatLimits_StaysFiniteAtUnitLength()
    {
        using var handler = new ScriptedHttpMessageHandler()
            .Respond(HttpStatusCode.OK, """{"data":[{"index":0,"embedding":[3e38,3e38,1]},{"index":1,"embedding":[1e-45,0,1]}]}""");
        IEmbeddingClient client = Client(handler, Options with { TruncateToDimension = true });

        IReadOnlyList<ReadOnlyMemory<float>> vectors = await client.EmbedAsync(["large", "small"], CancellationToken);

        float half = (float)Math.Sqrt(0.5);
        vectors[0].ToArray().Should().Equal(half, half);
        vectors[1].ToArray().Should().Equal(1f, 0f);
    }

    [TestMethod]
    [DataRow("""{"data":[{"index":0,"embedding":[1]}]}""", "1 dimensions", DisplayName = "shorter than the dimension")]
    [DataRow("""{"data":[{"index":0,"embedding":[0,0,1]}]}""", "all zero", DisplayName = "a prefix without direction")]
    [DataRow("""{"data":[{"index":0,"embedding":[1,0,1e39]}]}""", "not finite", DisplayName = "an infinite component behind the prefix")]
    public async Task Embed_TruncateToDimensionAndAnUnusableReply_IsContractFailure(string reply, string expected)
    {
        using var handler = new ScriptedHttpMessageHandler().Respond(HttpStatusCode.OK, reply);
        IEmbeddingClient client = Client(handler, Options with { TruncateToDimension = true });

        Func<Task> act = () => client.EmbedAsync(["only"], CancellationToken);

        (await act.Should().ThrowAsync<InferenceContractException>()).Which.Message.Should().Contain(expected);
    }

    [TestMethod]
    public async Task Embed_OverARealConnection_SendsTheBodyWithItsLength()
    {
        // WHY a socket: a recording handler buffers the content, which computes the length either
        // way; only the bytes on the wire show whether the body went out chunked.
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        Task<string> received = AnswerOnceAsync(listener, """{"data":[{"index":0,"embedding":[1,0]}]}""", CancellationToken);
        IEmbeddingClient client = GetServices().GetRequiredService<OpenAiCompatibleEmbeddingClientFactory>()(
            Options with { BaseUrl = new Uri($"http://127.0.0.1:{port}/v1") });

        IReadOnlyList<ReadOnlyMemory<float>> vectors = await client.EmbedAsync(["only"], CancellationToken);

        string head = await received;
        vectors.Should().ContainSingle().Which.ToArray().Should().Equal(1f, 0f);
        head.Should().StartWith("POST /v1/embeddings HTTP/1.1");
        head.Should().ContainEquivalentOf("Content-Length: ").And.NotContainEquivalentOf("Transfer-Encoding");
        head.Should().ContainEquivalentOf("Content-Type: application/json");
    }

    [TestMethod]
    public async Task Embed_NoInputs_ReturnsEmptyWithoutACall()
    {
        using var handler = new ScriptedHttpMessageHandler();
        IEmbeddingClient client = Client(handler, Options);

        (await client.EmbedAsync([], CancellationToken)).Should().BeEmpty();
        handler.Requests.Should().BeEmpty();
    }

    [TestMethod]
    public async Task Embed_MoreInputsThanABatch_SendsBatchesInOrder()
    {
        using var handler = new ScriptedHttpMessageHandler()
            .Respond(HttpStatusCode.OK, TwoVectors)
            .Respond(HttpStatusCode.OK, """{"data":[{"index":0,"embedding":[0.5,0.5]}]}""");
        IEmbeddingClient client = Client(handler, Options with { BatchSize = 2 });

        IReadOnlyList<ReadOnlyMemory<float>> vectors = await client.EmbedAsync(["a", "b", "c"], CancellationToken);

        vectors.Should().HaveCount(3);
        vectors[2].ToArray().Should().Equal(0.5f, 0.5f);
        handler.Requests.Should().HaveCount(2);
        handler.Requests[1].ContentText.Should().Contain("\"c\"").And.NotContain("\"a\"");
    }

    [TestMethod]
    public async Task Embed_NullInputs_Throw()
    {
        using var handler = new ScriptedHttpMessageHandler();
        IEmbeddingClient client = Client(handler, Options);

        await FluentActions.Awaiting(() => client.EmbedAsync(Missing.Reference<IReadOnlyList<string>>(), CancellationToken))
            .Should().ThrowAsync<ArgumentNullException>();
        await FluentActions.Awaiting(() => client.EmbedAsync([Missing.Reference<string>()], CancellationToken))
            .Should().ThrowAsync<ArgumentException>();
        handler.Requests.Should().BeEmpty();
    }

    [TestMethod]
    [DataRow(HttpStatusCode.InternalServerError)]
    [DataRow(HttpStatusCode.TooManyRequests)]
    [DataRow(HttpStatusCode.Unauthorized)]
    [DataRow(HttpStatusCode.TemporaryRedirect)]
    public async Task Embed_ErrorStatus_IsUnavailableAndNamesOnlyEndpointAndStatus(HttpStatusCode status)
    {
        using var handler = new ScriptedHttpMessageHandler().Respond(status, """{"error":"reply-detail"}""");
        IEmbeddingClient client = Client(handler, Options);

        Func<Task> act = () => client.EmbedAsync(["input-text"], CancellationToken);

        string message = (await act.Should().ThrowAsync<InferenceUnavailableException>()).Which.Message;
        message.Should().Contain("https://api.example.com/v1/embeddings").And.Contain(((int)status).ToString(CultureInfo.InvariantCulture));
        message.Should().NotContain(Key).And.NotContain("input-text").And.NotContain("reply-detail");
    }

    [TestMethod]
    [DataRow(HttpStatusCode.BadRequest)]
    [DataRow(HttpStatusCode.RequestEntityTooLarge)]
    [DataRow(HttpStatusCode.UnprocessableEntity)]
    public async Task Embed_RequestRejected_IsContractFailure(HttpStatusCode status)
    {
        using var handler = new ScriptedHttpMessageHandler().Respond(status, """{"error":"reply-detail"}""");
        IEmbeddingClient client = Client(handler, Options);

        Func<Task> act = () => client.EmbedAsync(["input-text"], CancellationToken);

        (await act.Should().ThrowAsync<InferenceContractException>()).Which.Message.Should().Contain("rejected").And.NotContain("reply-detail");
    }

    [TestMethod]
    public async Task Embed_TransportFailure_IsUnavailableWithoutTheTransportMessage()
    {
        using var handler = new ScriptedHttpMessageHandler().Throw(new HttpRequestException("dns-detail"));
        IEmbeddingClient client = Client(handler, Options);

        Func<Task> act = () => client.EmbedAsync(["a"], CancellationToken);

        InferenceUnavailableException exception = (await act.Should().ThrowAsync<InferenceUnavailableException>()).Which;
        exception.Message.Should().NotContain("dns-detail");
        exception.InnerException.Should().BeOfType<HttpRequestException>();
    }

    [TestMethod]
    public async Task Embed_EndpointNeverAnswers_TimesOutOnTheContainersClock()
    {
        using var handler = new ScriptedHttpMessageHandler().Hang();
        var clock = new ManualClock();
        IEmbeddingClient client = Client(handler, Options with { Timeout = TimeSpan.FromSeconds(5) }, clock);

        Task<IReadOnlyList<ReadOnlyMemory<float>>> pending = client.EmbedAsync(["a"], CancellationToken);
        await clock.WaitForPendingTimerAsync(CancellationToken);
        clock.Advance(TimeSpan.FromSeconds(5));

        await FluentActions.Awaiting(() => pending).Should().ThrowAsync<InferenceUnavailableException>();
    }

    [TestMethod]
    public async Task Embed_CallerCancels_PropagatesCancellation()
    {
        using var handler = new ScriptedHttpMessageHandler().Hang();
        IEmbeddingClient client = Client(handler, Options);
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(CancellationToken);

        Task<IReadOnlyList<ReadOnlyMemory<float>>> pending = client.EmbedAsync(["a"], cancellation.Token);
        await cancellation.CancelAsync();

        await FluentActions.Awaiting(() => pending).Should().ThrowAsync<OperationCanceledException>();
    }

    [TestMethod]
    [DataRow("<html>login</html>", DisplayName = "not JSON")]
    [DataRow("""{"data":null}""", DisplayName = "no data")]
    [DataRow("null", DisplayName = "null document")]
    [DataRow("""{"data":[{"index":0,"embedding":[1,0]}]}""", DisplayName = "too few embeddings")]
    [DataRow("""{"data":[{"index":0,"embedding":[1,0]},{"index":0,"embedding":[0,1]}]}""", DisplayName = "repeated index")]
    [DataRow("""{"data":[{"index":0,"embedding":[1,0]},{"index":2,"embedding":[0,1]}]}""", DisplayName = "index too large")]
    [DataRow("""{"data":[{"index":-1,"embedding":[1,0]},{"index":1,"embedding":[0,1]}]}""", DisplayName = "negative index")]
    [DataRow("""{"data":[{"index":0,"embedding":[1,0]},null]}""", DisplayName = "null item")]
    [DataRow("""{"data":[{"index":0,"embedding":[1,0]},{"index":1,"embedding":[0,1,0]}]}""", DisplayName = "wrong dimension")]
    [DataRow("""{"data":[{"index":0,"embedding":[1,0]},{"index":1}]}""", DisplayName = "missing embedding")]
    [DataRow("""{"data":[{"index":0,"embedding":[1,0]},{"index":1,"embedding":[1e39,0]}]}""", DisplayName = "infinite component")]
    public async Task Embed_ReplyOfWrongShape_IsContractFailureWithoutTheReply(string reply)
    {
        using var handler = new ScriptedHttpMessageHandler().Respond(HttpStatusCode.OK, reply);
        IEmbeddingClient client = Client(handler, Options);

        Func<Task> act = () => client.EmbedAsync(["first", "second"], CancellationToken);

        string message = (await act.Should().ThrowAsync<InferenceContractException>()).Which.Message;
        message.Should().Contain("https://api.example.com/v1/embeddings").And.NotContain("login");
    }

    [TestMethod]
    public void Factory_NullOrInvalidOptions_Throws()
    {
        OpenAiCompatibleEmbeddingClientFactory factory = GetServices().GetRequiredService<OpenAiCompatibleEmbeddingClientFactory>();

        ((Action)(() => factory(Missing.Reference<OpenAiCompatibleEmbeddingOptions>()))).Should().Throw<ArgumentNullException>();
        ((Action)(() => factory(Options with { Dimension = 0 }))).Should().Throw<InvalidOperationException>();
    }

    [TestMethod]
    public void Module_NoHostHandler_RegistersTheDirectHandlerOnce()
    {
        IServiceProvider services = GetServices();
        ILifetimeScope scope = services.GetRequiredService<ILifetimeScope>();

        HttpMessageHandler first = scope.ResolveNamed<HttpMessageHandler>(Module.HandlerName);
        HttpMessageHandler second = scope.ResolveNamed<HttpMessageHandler>(Module.HandlerName);

        SocketsHttpHandler direct = first.Should().BeOfType<SocketsHttpHandler>().Which;
        direct.UseProxy.Should().BeFalse();
        direct.AllowAutoRedirect.Should().BeFalse();
        second.Should().BeSameAs(first);
        services.GetRequiredService<OpenAiCompatibleEmbeddingClientFactory>()(Options).Should().NotBeNull();
    }

    // Accepts one connection, reads one request and answers it; returns the request's head.
    private static async Task<string> AnswerOnceAsync(TcpListener listener, string reply, CancellationToken cancellationToken)
    {
        using TcpClient connection = await listener.AcceptTcpClientAsync(cancellationToken);
        await using NetworkStream stream = connection.GetStream();
        var received = new List<byte>();
        byte[] buffer = new byte[4096];
        string text = string.Empty;
        int headEnd = -1;
        while (headEnd < 0 || !BodyIsComplete(text, headEnd))
        {
            int read = await stream.ReadAsync(buffer, cancellationToken);
            if (read == 0)
            {
                break;
            }

            received.AddRange(buffer.AsSpan(0, read));
            text = Encoding.Latin1.GetString([.. received]);
            headEnd = text.IndexOf("\r\n\r\n", StringComparison.Ordinal);
        }

        byte[] body = Encoding.UTF8.GetBytes(reply);
        string responseHead = $"HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n";
        await stream.WriteAsync(Encoding.ASCII.GetBytes(responseHead), cancellationToken);
        await stream.WriteAsync(body, cancellationToken);
        return headEnd < 0 ? text : text[..headEnd];
    }

    // A body with a declared length is complete when that many bytes followed the head; a chunked
    // one when its last chunk arrived.
    private static bool BodyIsComplete(string text, int headEnd)
    {
        string head = text[..headEnd];
        string body = text[(headEnd + 4)..];
        Match length = Regex.Match(head, @"^Content-Length: (\d+)\r?$", RegexOptions.IgnoreCase | RegexOptions.Multiline, TimeSpan.FromSeconds(1));
        return length.Success
            ? body.Length >= int.Parse(length.Groups[1].Value, CultureInfo.InvariantCulture)
            : body.EndsWith("0\r\n\r\n", StringComparison.Ordinal);
    }

    protected override void ConfigureContainer(ContainerBuilder builder)
    {
        base.ConfigureContainer(builder);
        builder.RegisterModule<Common.Module>();
    }

    private IEmbeddingClient Client(HttpMessageHandler handler, OpenAiCompatibleEmbeddingOptions options, TimeProvider? timeProvider = null)
        => GetServices(builder =>
        {
            builder.RegisterInstance(handler).Named<HttpMessageHandler>(Module.HandlerName).ExternallyOwned();
            if (timeProvider is not null)
            {
                builder.RegisterInstance(timeProvider).As<TimeProvider>();
            }
        }).GetRequiredService<OpenAiCompatibleEmbeddingClientFactory>()(options);
}
