namespace Pollky.Models;

/// <summary>
/// A single outbound HTTP request to be executed by the batch endpoint.
/// </summary>
public sealed class BatchRequestDto
{
    /// <summary>Caller-provided identifier used to correlate this request with its result.</summary>
    /// <example>order-api-1</example>
    public string? Id { get; init; }

    /// <summary>Absolute URL of the target API.</summary>
    /// <example>https://api.example.com/v2/orders</example>
    public string Url { get; init; } = null!;

    /// <summary>HTTP method. Defaults to GET when omitted.</summary>
    /// <example>GET</example>
    public string Method { get; init; } = "GET";

    /// <summary>Optional request body (serialised as JSON).</summary>
    public object? Body { get; init; }

    /// <summary>Media type for the body. Defaults to <c>application/json</c>.</summary>
    /// <example>application/json</example>
    public string? MediaType { get; init; } = "application/json";

    /// <summary>Optional extra HTTP headers to send with the request.</summary>
    public IDictionary<string, string>? Headers { get; init; }
}

/// <summary>
/// The outcome of a single request inside a batch.
/// </summary>
public sealed class BatchResultDto
{
    /// <summary>The correlation id supplied in the request.</summary>
    /// <example>order-api-1</example>
    public string? Id { get; init; }

    /// <summary><c>true</c> when the target API returned a 2xx response.</summary>
    public bool Success { get; init; }

    /// <summary>Deserialized response body (JSON) when <see cref="Success"/> is <c>true</c>.</summary>
    public object? Data { get; init; }

    /// <summary>Human-readable error message when <see cref="Success"/> is <c>false</c>.</summary>
    public string? Error { get; init; }

    /// <summary>HTTP status code returned by the target API, if available.</summary>
    public int? StatusCode { get; init; }
}
