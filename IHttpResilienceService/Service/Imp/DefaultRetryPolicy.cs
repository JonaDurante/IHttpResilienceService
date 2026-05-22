using System.Net;

namespace Pollky.Services;

/// <summary>
/// Default retry policy: exponential backoff with jitter.
/// Retries on server errors (5xx) and rate-limiting (429).
/// </summary>
public sealed class DefaultRetryPolicy : IRetryPolicy
{
    public bool IsRetryableStatusCode(HttpStatusCode statusCode) =>
        (int)statusCode >= 500 || statusCode == (HttpStatusCode)429;

    public Task WaitBeforeRetryAsync(int attempt, CancellationToken cancellationToken)
    {
        var baseDelayMs = (int)Math.Pow(2, attempt - 1) * 500;
        var jitter = Random.Shared.Next(0, 300);
        return Task.Delay(baseDelayMs + jitter, cancellationToken);
    }
}
