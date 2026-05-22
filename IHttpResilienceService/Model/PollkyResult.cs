using System.Net;

namespace Pollky.Models;

/// <summary>
/// The outcome of a single request executed by <see cref="Pollky.Services.IPollkyService"/>.
/// </summary>
public sealed class PollkyResult<T>
{
    /// <summary>The correlation id supplied in the original request.</summary>
    public string? Id { get; init; }

    /// <summary><c>true</c> when the target API returned a 2xx response.</summary>
    public bool Success { get; init; }

    /// <summary>Deserialized response body when <see cref="Success"/> is <c>true</c>.</summary>
    public T? Data { get; init; }

    /// <summary>Human-readable error message when <see cref="Success"/> is <c>false</c>.</summary>
    public string? Error { get; init; }

    /// <summary>HTTP status code returned by the target API, if available.</summary>
    public HttpStatusCode? StatusCode { get; init; }
}
