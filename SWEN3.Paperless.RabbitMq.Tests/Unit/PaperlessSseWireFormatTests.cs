using HttpJsonOptions = Microsoft.AspNetCore.Http.Json.JsonOptions;

namespace SWEN3.Paperless.RabbitMq.Tests.Unit;

/// <summary>
///     Pins the SSE wire format of <c>MapOcrEventStream</c> and <c>MapGenAIEventStream</c>.
///     Up to 2.3.x both endpoints sent anonymous camelCase projections; from 2.4.0 they stream the records
///     themselves on .NET 10+ (for typed OpenAPI events), and the bytes must stay the same.
/// </summary>
[SuppressMessage("Design", "MA0051:Method is too long")]
public static class PaperlessSseWireFormatTests
{
    private const string IdJson = "3f2504e0-4f89-11d3-9a0c-0305e82c3301";
    private const string TimestampJson = "2026-12-14T09:30:15.123+00:00";

    // Characters a JSON encoder may escape, so the comparisons cover escaping too.
    private const string Text = "Rechnung <Nr. 42> & Ä";

    // ASP.NET Core's HTTP JSON options, which the .NET 10+ path serializes with, use the relaxed encoder.
    private const string TextHttpJson = "\"Rechnung <Nr. 42> & Ä\"";

    // The .NET 8/9 fallback serializes with the JsonSerializer default options, which escape these characters.
    private const string TextDefaultJson = "\"Rechnung \\u003CNr. 42\\u003E \\u0026 \\u00C4\"";

#if NET10_0_OR_GREATER
    private const string TextWireJson = TextHttpJson;
#else
    private const string TextWireJson = TextDefaultJson;
#endif

    // 3f2504e0-4f89-11d3-9a0c-0305e82c3301
    private static readonly Guid Id = new(0x3f2504e0, 0x4f89, 0x11d3, 0x9a, 0x0c, 0x03, 0x05, 0xe8, 0x2c, 0x33, 0x01);
    private static readonly DateTimeOffset Timestamp = new(2026, 12, 14, 9, 30, 15, 123, TimeSpan.Zero);

    public static TheoryData<string, string?> OcrCases => new()
    {
        { "Completed", Text },
        { "Failed", null }
    };

    public static TheoryData<string?, string?> GenAICases => new()
    {
        { Text, null },
        { null, "Service error" }
    };

    /// <summary>
    ///     The record, serialized as ServerSentEventsResult does on .NET 10+ (ASP.NET Core's HTTP JSON defaults,
    ///     typed as the record), equals the 2.3.x anonymous projection serialized the same way (typed as object).
    /// </summary>
    [Theory]
    [MemberData(nameof(OcrCases))]
    public static void OcrEvent_Record_SerializesLikeLegacyProjection(string status, string? text)
    {
        var options = new HttpJsonOptions().SerializerOptions;
        var evt = new OcrEvent(Id, status, text, Timestamp);

        var recordJson = JsonSerializer.Serialize(evt, options);
        var legacyJson = JsonSerializer.Serialize(LegacyProjection(evt), options);

        recordJson.Should().Be(legacyJson);
        recordJson.Should().Be(OcrJson(status, text, TextHttpJson));
    }

    [Theory]
    [MemberData(nameof(GenAICases))]
    public static void GenAIEvent_Record_SerializesLikeLegacyProjection(string? summary, string? errorMessage)
    {
        var options = new HttpJsonOptions().SerializerOptions;
        var evt = new GenAIEvent(Id, summary, Timestamp, errorMessage);

        var recordJson = JsonSerializer.Serialize(evt, options);
        var legacyJson = JsonSerializer.Serialize(LegacyProjection(evt), options);

        recordJson.Should().Be(legacyJson);
        recordJson.Should().Be(GenAIJson(summary, errorMessage, TextHttpJson));
    }

    /// <summary>
    ///     End to end over TestServer: the exact frame the endpoint writes on this target
    ///     (the .NET 8/9 fallback or the typed .NET 10+ path).
    /// </summary>
    [Theory]
    [MemberData(nameof(OcrCases))]
    public static async Task MapOcrEventStream_WritesExactFrame(string status, string? text)
    {
        var expectedEvent = status is "Completed" ? "ocr-completed" : "ocr-failed";

        var frames = await ReadFramesAsync(endpoints => endpoints.MapOcrEventStream(),
            ["/api/v1/ocr-results"], new OcrEvent(Id, status, text, Timestamp));

        frames[0].Should().Equal($"event: {expectedEvent}", $"data: {OcrJson(status, text, TextWireJson)}",
            string.Empty);
    }

    [Theory]
    [MemberData(nameof(GenAICases))]
    public static async Task MapGenAIEventStream_WritesExactFrame(string? summary, string? errorMessage)
    {
        var expectedEvent = string.IsNullOrEmpty(summary) ? "genai-failed" : "genai-completed";

        var frames = await ReadFramesAsync(endpoints => endpoints.MapGenAIEventStream(),
            ["/api/v1/events/genai"], new GenAIEvent(Id, summary, Timestamp, errorMessage));

        frames[0].Should().Equal($"event: {expectedEvent}",
            $"data: {GenAIJson(summary, errorMessage, TextWireJson)}", string.Empty);
    }

    /// <summary>
    ///     Before and after in one host: the 2.3.x mapping (the anonymous projection through the unchanged
    ///     projection overload of MapSse) and MapOcrEventStream receive the same events and must write the same bytes.
    /// </summary>
    [Fact]
    public static async Task MapOcrEventStream_WritesSameFramesAsLegacyProjection()
    {
        var frames = await ReadFramesAsync(endpoints =>
            {
                endpoints.MapOcrEventStream();
                endpoints.MapSse<OcrEvent>("/legacy", LegacyProjection,
                    static result => result.Status is "Completed" ? "ocr-completed" : "ocr-failed");
            },
            ["/api/v1/ocr-results", "/legacy"],
            new OcrEvent(Id, "Completed", Text, Timestamp),
            new OcrEvent(Id, "Failed", null, Timestamp));

        frames[0].Should().HaveCount(6).And.Equal(frames[1]);
    }

    [Fact]
    public static async Task MapGenAIEventStream_WritesSameFramesAsLegacyProjection()
    {
        var frames = await ReadFramesAsync(endpoints =>
            {
                endpoints.MapGenAIEventStream();
                endpoints.MapSse<GenAIEvent>("/legacy", LegacyProjection,
                    static result => !string.IsNullOrEmpty(result.Summary) ? "genai-completed" : "genai-failed");
            },
            ["/api/v1/events/genai", "/legacy"],
            new GenAIEvent(Id, Text, Timestamp),
            new GenAIEvent(Id, null, Timestamp, "Service error"));

        frames[0].Should().HaveCount(6).And.Equal(frames[1]);
    }

    // The payload projections MapOcrEventStream and MapGenAIEventStream used up to 2.3.x.
    private static object LegacyProjection(OcrEvent result) => new
    {
        jobId = result.JobId,
        status = result.Status,
        text = result.Text,
        processedAt = result.ProcessedAt
    };

    private static object LegacyProjection(GenAIEvent result) => new
    {
        documentId = result.DocumentId,
        summary = result.Summary,
        generatedAt = result.GeneratedAt,
        errorMessage = result.ErrorMessage
    };

    private static string OcrJson(string status, string? text, string textJson) =>
        $"{{\"jobId\":\"{IdJson}\",\"status\":\"{status}\",\"text\":{(text is null ? "null" : textJson)},\"processedAt\":\"{TimestampJson}\"}}";

    private static string GenAIJson(string? summary, string? errorMessage, string textJson) =>
        $"{{\"documentId\":\"{IdJson}\",\"summary\":{(summary is null ? "null" : textJson)},\"generatedAt\":\"{TimestampJson}\",\"errorMessage\":{(errorMessage is null ? "null" : $"\"{errorMessage}\"")}}}";

    /// <summary>
    ///     Connects one client per path, publishes the messages once and returns each client's lines
    ///     (three per message: event, data, blank).
    /// </summary>
    private static async Task<string?[][]> ReadFramesAsync<T>(Action<IEndpointRouteBuilder> map, string[] paths,
        params T[] messages) where T : class
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        cts.CancelAfter(TimeSpan.FromSeconds(30));

        var fakeStream = new FakeCompletableSseStream<T>();
        var (host, server) = await SseTestHelpers.CreateSseTestServerAsync<T>(
            configureServices: s => s.AddSingleton<ISseStream<T>>(fakeStream),
            configureEndpoints: map);

        using var _ = host;
        using var client = server.CreateClient();
        client.Timeout = Timeout.InfiniteTimeSpan;

        var responseTasks = paths
            .Select(path => client.GetAsync(path, HttpCompletionOption.ResponseHeadersRead, cts.Token))
            .ToArray();
        await SseTestHelpers.WaitForClientsAsync(fakeStream, expectedClients: paths.Length,
            cancellationToken: cts.Token);

        foreach (var message in messages)
            fakeStream.Publish(message);
        fakeStream.Complete();

        var frames = new string?[paths.Length][];
        for (var i = 0; i < paths.Length; i++)
        {
            using var response = await responseTasks[i];
            response.EnsureSuccessStatusCode();
            response.Content.Headers.ContentType?.MediaType.Should().Be("text/event-stream");

            await using var body = await response.Content.ReadAsStreamAsync(cts.Token);
            using var reader = new StreamReader(body, Encoding.UTF8);

            var lines = new string?[messages.Length * 3];
            for (var line = 0; line < lines.Length; line++)
                lines[line] = await reader.ReadLineAsync(cts.Token);
            frames[i] = lines;
        }

        return frames;
    }
}
