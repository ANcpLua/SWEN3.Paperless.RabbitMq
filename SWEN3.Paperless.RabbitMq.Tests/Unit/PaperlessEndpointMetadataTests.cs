using Microsoft.AspNetCore.Http.Metadata;
#if NET10_0_OR_GREATER
using System.Net.ServerSentEvents;
#endif

namespace SWEN3.Paperless.RabbitMq.Tests.Unit;

/// <summary>
///     The endpoint metadata the OpenAPI generator reads: endpoint names (operation IDs) on every target, and on
///     .NET 10+ the typed <c>SseItem&lt;T&gt;</c> response that becomes the OpenAPI 3.2 <c>itemSchema</c>.
/// </summary>
public static class PaperlessEndpointMetadataTests
{
    [Theory]
    [InlineData("/api/v1/ocr-results", "StreamOcrEvents")]
    [InlineData("/api/v1/events/genai", "StreamGenAIEvents")]
    public static async Task PaperlessStreams_HaveEndpointNames(string pattern, string expectedName)
    {
        await using var app = await CreateAppAsync();

        var endpoint = FindEndpoint(app, pattern);

        endpoint.Metadata.GetMetadata<IEndpointNameMetadata>()
            .Should().BeAssignableTo<IEndpointNameMetadata>()
            .Which.EndpointName.Should().Be(expectedName);
    }

#if NET10_0_OR_GREATER
    [Theory]
    [InlineData("/api/v1/ocr-results", typeof(SseItem<OcrEvent>))]
    [InlineData("/api/v1/events/genai", typeof(SseItem<GenAIEvent>))]
    public static async Task PaperlessStreams_DeclareTypedSseItemResponse(string pattern, Type expectedType)
    {
        await using var app = await CreateAppAsync();

        var endpoint = FindEndpoint(app, pattern);

        var produces = endpoint.Metadata.GetOrderedMetadata<IProducesResponseTypeMetadata>()
            .Should().ContainSingle(m => m.StatusCode == 200).Subject;
        produces.Type.Should().Be(expectedType);
        produces.ContentTypes.Should().Equal("text/event-stream");
    }

    [Fact]
    public static async Task MapSse_WithEventTypeSelector_DeclaresTypedSseItemResponse()
    {
        await using var app = await CreateAppAsync(e =>
            e.MapSse<Messages.SseTestEvent>("/custom", _ => "evt"));

        var endpoint = FindEndpoint(app, "/custom");

        endpoint.Metadata.GetOrderedMetadata<IProducesResponseTypeMetadata>()
            .Should().ContainSingle(m => m.StatusCode == 200)
            .Which.Type.Should().Be<SseItem<Messages.SseTestEvent>>();
    }
#endif

    private static async Task<WebApplication> CreateAppAsync(Action<IEndpointRouteBuilder>? map = null)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddSseStream<OcrEvent>();
        builder.Services.AddSseStream<GenAIEvent>();
        builder.Services.AddSseStream<Messages.SseTestEvent>();

        var app = builder.Build();
        app.MapOcrEventStream();
        app.MapGenAIEventStream();
        map?.Invoke(app);

        await app.StartAsync(TestContext.Current.CancellationToken);
        return app;
    }

    private static RouteEndpoint FindEndpoint(WebApplication app, string pattern) =>
        ((IEndpointRouteBuilder)app).DataSources
        .SelectMany(source => source.Endpoints)
        .OfType<RouteEndpoint>()
        .Should().ContainSingle(e => e.RoutePattern.RawText == pattern).Subject;
}
