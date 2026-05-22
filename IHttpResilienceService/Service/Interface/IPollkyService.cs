using Pollky.Models;

namespace Pollky.Services;

public interface IPollkyService
{
    /// <summary>
    /// Sends multiple requests in parallel, each retried up to <paramref name="maxAttempts"/>.
    /// Returns one result per request (success or error).
    /// </summary>
    Task<IEnumerable<PollkyResult<T>>> PollAsync<T>(
        IEnumerable<PollkyRequest<T>> requests,
        int maxAttempts = 3,
        int maxConcurrency = 8,
        CancellationToken cancellationToken = default);
}