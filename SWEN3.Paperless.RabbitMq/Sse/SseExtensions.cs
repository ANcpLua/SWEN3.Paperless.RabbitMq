using System.Runtime.CompilerServices;
using System.Text.Json;
#if NET10_0_OR_GREATER
using System.Net.ServerSentEvents;
#endif
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
#if NET10_0_OR_GREATER
using Microsoft.AspNetCore.Http.HttpResults;
#endif
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace SWEN3.Paperless.RabbitMq.Sse;

/// <summary>
///     Extension methods for adding and mapping Server-Sent Events (SSE) streaming services.
/// </summary>
public static class SseExtensions
{
    /// <summary>
    ///     Registers the necessary services for Server-Sent Events (SSE) streaming into the dependency injection container.
    /// </summary>
    /// <typeparam name="T">
    ///     The type of events to be streamed. Must be a reference type (class).
    /// </typeparam>
    /// <param name="services">
    ///     The <see cref="IServiceCollection"/> to add the services to.
    /// </param>
    /// <returns>
    ///     The <see cref="IServiceCollection"/> so that additional calls can be chained.
    /// </returns>
    /// <remarks>
    ///     <para>
    ///         Registers <see cref="ISseStream{T}"/> as a singleton, ensuring a single shared stream instance
    ///         manages subscriptions for all clients.
    ///     </para>
    ///     <para>
    ///         <strong>Note:</strong> If you are using <c>AddPaperlessRabbitMq</c>, the OCR event stream is automatically
    ///         registered when <c>includeOcrResultStream</c> is set to <see langword="true"/>.
    ///     </para>
    /// </remarks>
    /// <example>
    ///     <code>
    ///         // Register a custom event stream
    ///         services.AddSseStream&lt;MyCustomEvent&gt;();
    ///     </code>
    /// </example>
    public static IServiceCollection AddSseStream<T>(this IServiceCollection services) where T : class
    {
        services.AddSingleton<ISseStream<T>, SseStream<T>>();
        return services;
    }

    /// <summary>
    ///     Maps a GET endpoint that streams Server-Sent Events (SSE) to connected clients.
    /// </summary>
    /// <typeparam name="T">
    ///     The type of the event object being streamed.
    /// </typeparam>
    /// <param name="endpoints">
    ///     The <see cref="IEndpointRouteBuilder"/> to add the route to.
    /// </param>
    /// <param name="pattern">
    ///     The URL pattern for the endpoint (e.g., <c>"/api/events"</c>).
    /// </param>
    /// <param name="payloadSelector">
    ///     A function that projects the internal event object <typeparamref name="T"/> into the payload object
    ///     that will be serialized to JSON and sent to the client.
    /// </param>
    /// <param name="eventTypeSelector">
    ///     A function that determines the SSE "event" type string (e.g., "message", "update") for the client to listen for.
    /// </param>
    /// <returns>
    ///     A <see cref="RouteHandlerBuilder"/> that can be used to further configure the endpoint (e.g., adding authorization).
    /// </returns>
    /// <remarks>
    ///     <para>
    ///         This method handles the entire lifecycle of an SSE connection:
    ///     </para>
    ///     <list type="bullet">
    ///         <item><description>Generates a unique Client ID for the connection.</description></item>
    ///         <item><description>Subscribes the client to the <see cref="ISseStream{T}"/>.</description></item>
    ///         <item><description>Streams events asynchronously as they are published.</description></item>
    ///         <item><description>Automatically unsubscribes and cleans up resources when the client disconnects.</description></item>
    ///     </list>
    /// </remarks>
    public static RouteHandlerBuilder MapSse<T>(this IEndpointRouteBuilder endpoints, string pattern,
        Func<T, object> payloadSelector, Func<T, string> eventTypeSelector) where T : class
    {
#if NET10_0_OR_GREATER
        return MapSseNet10<T, object>(endpoints, pattern, payloadSelector, eventTypeSelector);
#else
        return MapSseFallback(endpoints, pattern, payloadSelector, eventTypeSelector);
#endif
    }

    /// <summary>
    ///     Maps a GET endpoint that streams Server-Sent Events (SSE) to connected clients,
    ///     serializing the entire event object as the payload.
    /// </summary>
    /// <typeparam name="T">
    ///     The type of the event object being streamed.
    /// </typeparam>
    /// <param name="endpoints">
    ///     The <see cref="IEndpointRouteBuilder"/> to add the route to.
    /// </param>
    /// <param name="pattern">
    ///     The URL pattern for the endpoint (e.g., <c>"/api/events"</c>).
    /// </param>
    /// <param name="eventTypeSelector">
    ///     A function that determines the SSE "event" type string (e.g., "message", "update") for the client to listen for.
    /// </param>
    /// <returns>
    ///     A <see cref="RouteHandlerBuilder"/> that can be used to further configure the endpoint (e.g., adding authorization).
    /// </returns>
    /// <remarks>
    ///     <para>
    ///         This is a simplified overload that serializes the entire event object as JSON.
    ///         Use this when you don't need to transform the event before sending.
    ///     </para>
    ///     <para>
    ///         On .NET 10+, the endpoint streams <c>SseItem&lt;T&gt;</c> through <c>TypedResults.ServerSentEvents</c>:
    ///         the event object is serialized with the application's HTTP JSON options
    ///         (<see cref="JsonSerializerDefaults.Web"/>, camelCase property naming, unless configured otherwise),
    ///         and the endpoint's response metadata names <c>SseItem&lt;T&gt;</c>, so a generated OpenAPI document
    ///         describes the event payload as <typeparamref name="T"/>.
    ///     </para>
    ///     <para>
    ///         On .NET 8 and 9, the event object is serialized with the <see cref="JsonSerializer"/> default options
    ///         (property names as declared).
    ///     </para>
    /// </remarks>
    /// <example>
    ///     <code>
    ///         app.MapSse&lt;NotificationEvent&gt;("/api/notifications", evt => evt.Type);
    ///     </code>
    /// </example>
    public static RouteHandlerBuilder MapSse<T>(this IEndpointRouteBuilder endpoints, string pattern,
        Func<T, string> eventTypeSelector) where T : class
    {
#if NET10_0_OR_GREATER
        // ServerSentEvents writes an SseItem<string> raw; up to 2.3.x a string went out as a JSON string, so
        // strings keep the object payload and only records get the typed item (and their OpenAPI schema).
        if (typeof(T) == typeof(string))
        {
            return MapSseNet10<T, object>(endpoints, pattern, static item => item, eventTypeSelector);
        }

        return MapSseNet10<T, T>(endpoints, pattern, static item => item, eventTypeSelector);
#else
        return MapSseFallback<T>(endpoints, pattern, static item => item, eventTypeSelector);
#endif
    }

    /// <summary>
    ///     Maps a GET endpoint that streams Server-Sent Events (SSE) to connected clients
    ///     with a fixed event type for all events.
    /// </summary>
    /// <typeparam name="T">
    ///     The type of the event object being streamed.
    /// </typeparam>
    /// <param name="endpoints">
    ///     The <see cref="IEndpointRouteBuilder"/> to add the route to.
    /// </param>
    /// <param name="pattern">
    ///     The URL pattern for the endpoint (e.g., <c>"/api/events"</c>).
    /// </param>
    /// <param name="eventType">
    ///     The fixed SSE "event" type string used for all events (e.g., "heartbeat", "notification").
    /// </param>
    /// <returns>
    ///     A <see cref="RouteHandlerBuilder"/> that can be used to further configure the endpoint (e.g., adding authorization).
    /// </returns>
    /// <remarks>
    ///     <para>
    ///         This is the simplest overload for streams where all events share the same type.
    ///         The entire event object is serialized as JSON.
    ///     </para>
    ///     <para>
    ///         On .NET 10+, this uses the <c>TypedResults.ServerSentEvents</c> overload that accepts a fixed event type:
    ///         the event object is serialized with the application's HTTP JSON options (camelCase by default), and
    ///         the endpoint's response metadata names <c>SseItem&lt;T&gt;</c> for OpenAPI.
    ///         On .NET 8 and 9, the event object is serialized with the <see cref="JsonSerializer"/> default options.
    ///     </para>
    /// </remarks>
    /// <example>
    ///     <code>
    ///         // All events will have event type "heartbeat"
    ///         app.MapSse&lt;HeartbeatEvent&gt;("/api/heartbeat", "heartbeat");
    ///     </code>
    /// </example>
    public static RouteHandlerBuilder MapSse<T>(this IEndpointRouteBuilder endpoints, string pattern,
        string eventType) where T : class
    {
#if NET10_0_OR_GREATER
        return MapSseNet10FixedType<T>(endpoints, pattern, eventType);
#else
        return MapSseFallback<T>(endpoints, pattern, item => item, _ => eventType);
#endif
    }

#if NET10_0_OR_GREATER
    /// <summary>
    ///     .NET 10+ implementation using native ServerSentEvents API.
    ///     This method is only compiled on .NET 10+ and is excluded from coverage on other frameworks.
    /// </summary>
    /// <remarks>
    ///     The route handler is declared to return <see cref="ServerSentEventsResult{T}"/> of
    ///     <typeparamref name="TPayload"/>, whose endpoint metadata names <c>SseItem&lt;TPayload&gt;</c>
    ///     with <c>text/event-stream</c>. ASP.NET Core 11 turns that into an OpenAPI 3.2 <c>itemSchema</c>
    ///     whose <c>data</c> references the <typeparamref name="TPayload"/> schema; with
    ///     <typeparamref name="TPayload"/> = <see cref="object"/> (the projection overload) the payload stays untyped.
    /// </remarks>
    private static RouteHandlerBuilder MapSseNet10<TSource, TPayload>(
        IEndpointRouteBuilder endpoints,
        string pattern,
        Func<TSource, TPayload> payloadSelector,
        Func<TSource, string> eventTypeSelector) where TSource : class
    {
        return endpoints.MapGet(pattern, ServerSentEventsResult<TPayload> (ISseStream<TSource> stream, HttpContext context) =>
        {
            var clientId = Guid.NewGuid();
            var reader = stream.Subscribe(clientId);
            context.RequestAborted.Register(() => stream.Unsubscribe(clientId));

            return TypedResults.ServerSentEvents(StreamEventsAsync(context.RequestAborted));

            async IAsyncEnumerable<SseItem<TPayload>> StreamEventsAsync([EnumeratorCancellation] CancellationToken ct)
            {
                await foreach (var item in reader.ReadAllAsync(ct))
                {
                    var payload = payloadSelector(item);
                    var eventType = eventTypeSelector(item);
                    yield return new SseItem<TPayload>(payload, eventType);
                }
            }
        });
    }

    /// <summary>
    ///     .NET 10+ optimized implementation for fixed event types.
    ///     Uses the simpler TypedResults.ServerSentEvents overload that accepts a fixed event type.
    /// </summary>
    private static RouteHandlerBuilder MapSseNet10FixedType<T>(
        IEndpointRouteBuilder endpoints,
        string pattern,
        string eventType) where T : class
    {
        return endpoints.MapGet(pattern, ServerSentEventsResult<T> (ISseStream<T> stream, HttpContext context) =>
        {
            var clientId = Guid.NewGuid();
            var reader = stream.Subscribe(clientId);
            context.RequestAborted.Register(() => stream.Unsubscribe(clientId));

            // Use the simplified overload - BCL handles SseItem wrapping
            return TypedResults.ServerSentEvents(reader.ReadAllAsync(context.RequestAborted), eventType: eventType);
        });
    }
#endif

#if !NET10_0_OR_GREATER
    /// <summary>
    ///     .NET 8/9 fallback implementation with manual SSE formatting.
    ///     This method is only compiled on .NET 8/9 and is excluded from coverage on .NET 10+.
    /// </summary>
    private static RouteHandlerBuilder MapSseFallback<T>(
        IEndpointRouteBuilder endpoints,
        string pattern,
        Func<T, object> payloadSelector,
        Func<T, string> eventTypeSelector) where T : class
    {
        return endpoints.MapGet(pattern, async (ISseStream<T> stream, HttpContext context, CancellationToken ct) =>
        {
            var clientId = Guid.NewGuid();
            var reader = stream.Subscribe(clientId);
            try
            {
                context.Response.Headers.CacheControl = "no-cache";
                context.Response.Headers.Connection = "keep-alive";
                context.Response.Headers.ContentType = "text/event-stream";

                // Start the response so headers are sent immediately, even before the first event
                await context.Response.StartAsync(ct).ConfigureAwait(false);

                await foreach (var item in reader.ReadAllAsync(ct).ConfigureAwait(false))
                {
                    var payload = payloadSelector(item);
                    var eventType = eventTypeSelector(item);
                    var json = JsonSerializer.Serialize(payload);
                    await context.Response.WriteAsync($"event: {eventType}\n", ct).ConfigureAwait(false);
                    await context.Response.WriteAsync($"data: {json}\n\n", ct).ConfigureAwait(false);
                    await context.Response.Body.FlushAsync(ct).ConfigureAwait(false);
                }
            }
            finally
            {
                stream.Unsubscribe(clientId);
            }
        });
    }
#endif
}
