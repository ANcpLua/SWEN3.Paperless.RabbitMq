#if NET11_0_OR_GREATER
using System.Text.Json.Nodes;

namespace SWEN3.Paperless.RabbitMq.Tests.Unit;

/// <summary>
///     The OpenAPI document ASP.NET Core 11 generates for the two Paperless streams, as a consumer app sees it:
///     the test project's net11.0 build references the library's net10.0 asset, like a .NET 11 app using the package.
/// </summary>
public static class PaperlessSseOpenApiTests
{
    [Theory]
    [InlineData("/api/v1/ocr-results", "StreamOcrEvents", "OcrEvent", new[] { "jobId", "status", "text", "processedAt" })]
    [InlineData("/api/v1/events/genai", "StreamGenAIEvents", "GenAIEvent",
        new[] { "documentId", "summary", "generatedAt", "errorMessage" })]
    public static async Task OpenApiDocument_DescribesTypedSseEvents(string path, string expectedOperationId,
        string expectedSchema, string[] expectedProperties)
    {
        var document = await GetOpenApiDocumentAsync();

        document["openapi"]!.GetValue<string>().Should().StartWith("3.2");

        var operation = document["paths"]![path]!["get"]!;
        operation["operationId"]!.GetValue<string>().Should().Be(expectedOperationId);

        var itemSchema = operation["responses"]!["200"]!["content"]!["text/event-stream"]!["itemSchema"]!;
        itemSchema["required"]!.AsArray().Select(n => n!.GetValue<string>()).Should().Equal("data");
        itemSchema["properties"]!["data"]!["$ref"]!.GetValue<string>()
            .Should().Be($"#/components/schemas/{expectedSchema}");
        itemSchema["properties"]!["event"]!["type"]!.GetValue<string>().Should().Be("string");

        var schemaProperties = document["components"]!["schemas"]![expectedSchema]!["properties"]!.AsObject();
        schemaProperties.Select(p => p.Key).Should().Equal(expectedProperties);
    }

    private static async Task<JsonNode> GetOpenApiDocumentAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddOpenApi();
        builder.Services.AddSseStream<OcrEvent>();
        builder.Services.AddSseStream<GenAIEvent>();

        await using var app = builder.Build();
        app.MapOpenApi();
        app.MapOcrEventStream();
        app.MapGenAIEventStream();
        await app.StartAsync(ct);

        using var client = app.GetTestClient();
        var json = await client.GetStringAsync("/openapi/v1.json", ct);
        return JsonNode.Parse(json)!;
    }
}
#endif
