using System.Net;

namespace Pollky.Services;

/// <summary>
/// Defines the retry behavior for transient HTTP failures.
/// Implement this interface to customize which status codes trigger retries
/// and the delay strategy between attempts.
/// </summary>
public interface IRetryPolicy
{
    /// <summary>Returns <c>true</c> when the given status code should trigger a retry.</summary>
    bool IsRetryableStatusCode(HttpStatusCode statusCode);

    /// <summary>Waits an appropriate amount of time before the next retry attempt.</summary>
    Task WaitBeforeRetryAsync(int attempt, CancellationToken cancellationToken);
}
