namespace Pollky.Models;

/// <summary>
/// Describes a single outbound HTTP request to be executed with retry resilience.
/// <typeparamref name="T"/> is the expected deserialized response type.
/// </summary>
public sealed class PollkyRequest<T>
{
    /// <summary>Absolute URL of the target API.</summary>
    public string Url { get; init; } = null!;

    /// <summary>HTTP method. Defaults to <see cref="HttpMethod.Get"/>.</summary>
    public HttpMethod Method { get; init; } = HttpMethod.Get;

    /// <summary>Optional request body. Serialized as JSON unless it is an <see cref="HttpContent"/> instance.</summary>
    public object? Body { get; init; }

    /// <summary>Media type for the body. Defaults to <c>application/json</c>.</summary>
    public string? MediaType { get; init; } = "application/json";

    /// <summary>Optional extra HTTP headers.</summary>
    public IDictionary<string, string>? Headers { get; init; }

    /// <summary>
    /// Optional custom response parser. When <c>null</c>, the response body is
    /// deserialized as JSON into <typeparamref name="T"/>.
    /// </summary>
    public Func<HttpResponseMessage, CancellationToken, Task<T>>? ResponseParser { get; init; }

    /// <summary>Caller-provided identifier used to correlate this request with its result.</summary>
    public string? Id { get; init; }
}
