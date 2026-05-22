using System.Collections.Concurrent;
using System.Net;
using System.Text;
using Pollky.Models;
using Pollky.Services;

namespace Pollky.Test.Helpers;

/// <summary>Retry policy with zero delay — keeps tests fast.</summary>
public sealed class NoDelayRetryPolicy : IRetryPolicy
{
    public bool IsRetryableStatusCode(HttpStatusCode statusCode) =>
        (int)statusCode >= 500 || statusCode == (HttpStatusCode)429;

    public Task WaitBeforeRetryAsync(int attempt, CancellationToken cancellationToken) =>
        Task.CompletedTask;
}

/// <summary>Retry policy that never retries — useful to verify policy is respected.</summary>
public sealed class NeverRetryPolicy : IRetryPolicy
{
    public bool IsRetryableStatusCode(HttpStatusCode statusCode) => false;

    public Task WaitBeforeRetryAsync(int attempt, CancellationToken cancellationToken) =>
        Task.CompletedTask;
}

/// <summary>Simple DTO used across service tests.</summary>
public sealed class TestDto
{
    public int Id { get; set; }
    public string? Name { get; set; }
}

/// <summary>
/// Thread-safe mock <see cref="HttpMessageHandler"/> that returns pre-configured
/// responses and captures every request for later assertions.
/// </summary>
public sealed class MockHttpMessageHandler : HttpMessageHandler
{
    private readonly ConcurrentQueue<HttpResponseMessage> _responses = new();
    private readonly ConcurrentBag<CapturedRequest> _capturedRequests = new();
    private Func<HttpRequestMessage, HttpResponseMessage>? _defaultHandler;

    public IReadOnlyCollection<CapturedRequest> CapturedRequests => _capturedRequests;
    public int CallCount => _capturedRequests.Count;

    /// <summary>Set a fallback handler invoked when the response queue is empty.</summary>
    public void SetDefaultHandler(Func<HttpRequestMessage, HttpResponseMessage> handler)
        => _defaultHandler = handler;

    /// <summary>Enqueue a response with optional JSON body.</summary>
    public void EnqueueResponse(HttpStatusCode statusCode, string? jsonContent = null)
    {
        var resp = new HttpResponseMessage(statusCode)
        {
            Content = new StringContent(
                jsonContent ?? "{}",
                Encoding.UTF8,
                "application/json")
        };
        _responses.Enqueue(resp);
    }

    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request, CancellationToken cancellationToken)
    {
        string? body = null;
        if (request.Content != null)
            body = await request.Content.ReadAsStringAsync(cancellationToken);

        var headers = new Dictionary<string, string>();
        foreach (var h in request.Headers)
            headers[h.Key] = string.Join(",", h.Value);

        _capturedRequests.Add(new CapturedRequest(request.Method, request.RequestUri!, body, headers));

        if (_responses.TryDequeue(out var queued))
            return queued;

        if (_defaultHandler != null)
            return _defaultHandler(request);

        return new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("{}", Encoding.UTF8, "application/json")
        };
    }
}

public sealed record CapturedRequest(
    HttpMethod Method,
    Uri Uri,
    string? Body,
    Dictionary<string, string> Headers);

/// <summary>Minimal <see cref="IHttpClientFactory"/> backed by a single handler.</summary>
public sealed class MockHttpClientFactory : IHttpClientFactory
{
    private readonly HttpMessageHandler _handler;
    public MockHttpClientFactory(HttpMessageHandler handler) => _handler = handler;
    public HttpClient CreateClient(string name) => new(_handler) { BaseAddress = new Uri("http://localhost") };
}

/// <summary>Stub used by controller tests to avoid hitting real HTTP.</summary>
public sealed class StubPollkyService : IPollkyService
{
    public object? ResultToReturn { get; set; }

    public Task<IEnumerable<PollkyResult<T>>> PollAsync<T>(
        IEnumerable<PollkyRequest<T>> requests,
        int maxAttempts = 3,
        int maxConcurrency = 8,
        CancellationToken cancellationToken = default)
    {
        if (ResultToReturn is IEnumerable<PollkyResult<T>> typed)
            return Task.FromResult(typed);

        // Default: return a success stub per request
        var results = requests.Select(r => new PollkyResult<T>
        {
            Id = r.Id,
            Success = true,
            Data = default,
            StatusCode = HttpStatusCode.OK
        });
        return Task.FromResult(results);
    }
}
