using System.Net;
using System.Text;
using Pollky.Models;
using Pollky.Services;
using Pollky.Test.Helpers;
using Xunit;

namespace Pollky.Test;

public class PollkyServiceTests
{
    private static (PollkyService Service, MockHttpMessageHandler Handler) CreateService(
        IRetryPolicy? retryPolicy = null)
    {
        var handler = new MockHttpMessageHandler();
        var factory = new MockHttpClientFactory(handler);
        var service = new PollkyService(factory, retryPolicy ?? new NoDelayRetryPolicy());
        return (service, handler);
    }

    // ── Happy-path ──────────────────────────────────────────────

    [Fact]
    public async Task SingleRequest_Success_ReturnsDeserializedData()
    {
        var (service, handler) = CreateService();
        handler.EnqueueResponse(HttpStatusCode.OK, """{"id":1,"name":"test"}""");

        var requests = new[] { new PollkyRequest<TestDto> { Id = "r1", Url = "http://api.test/data" } };
        var results = (await service.PollAsync(requests, maxAttempts: 1)).ToList();

        Assert.Single(results);
        Assert.True(results[0].Success);
        Assert.Equal("r1", results[0].Id);
        Assert.Equal(1, results[0].Data!.Id);
        Assert.Equal("test", results[0].Data!.Name);
        Assert.Equal(HttpStatusCode.OK, results[0].StatusCode);
    }

    [Fact]
    public async Task MultipleRequests_AllSucceed_ReturnsAllResults()
    {
        var (service, handler) = CreateService();
        handler.SetDefaultHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("""{"id":99,"name":"ok"}""", Encoding.UTF8, "application/json")
        });

        var requests = Enumerable.Range(1, 5)
            .Select(i => new PollkyRequest<TestDto> { Id = $"r{i}", Url = $"http://api.test/item/{i}" })
            .ToList();

        var results = (await service.PollAsync(requests, maxAttempts: 1)).ToList();

        Assert.Equal(5, results.Count);
        Assert.All(results, r => Assert.True(r.Success));
    }

    [Fact]
    public async Task RequestId_IsPreservedInResult()
    {
        var (service, handler) = CreateService();
        handler.EnqueueResponse(HttpStatusCode.OK, """{"id":1,"name":"x"}""");

        var requests = new[] { new PollkyRequest<TestDto> { Id = "my-correlation-id", Url = "http://api.test/data" } };
        var results = (await service.PollAsync(requests, maxAttempts: 1)).ToList();

        Assert.Equal("my-correlation-id", results[0].Id);
    }

    // ── Retry behaviour ─────────────────────────────────────────

    [Fact]
    public async Task ServerError500_RetriesAndSucceedsOnSecondAttempt()
    {
        var (service, handler) = CreateService();
        handler.EnqueueResponse(HttpStatusCode.InternalServerError);
        handler.EnqueueResponse(HttpStatusCode.OK, """{"id":1,"name":"recovered"}""");

        var requests = new[] { new PollkyRequest<TestDto> { Id = "r1", Url = "http://api.test/data" } };
        var results = (await service.PollAsync(requests, maxAttempts: 3)).ToList();

        Assert.True(results[0].Success);
        Assert.Equal("recovered", results[0].Data!.Name);
        Assert.Equal(2, handler.CallCount);
    }

    [Fact]
    public async Task TooManyRequests429_RetriesAndSucceeds()
    {
        var (service, handler) = CreateService();
        handler.EnqueueResponse((HttpStatusCode)429);
        handler.EnqueueResponse(HttpStatusCode.OK, """{"id":2,"name":"ok"}""");

        var requests = new[] { new PollkyRequest<TestDto> { Id = "r1", Url = "http://api.test/data" } };
        var results = (await service.PollAsync(requests, maxAttempts: 3)).ToList();

        Assert.True(results[0].Success);
        Assert.Equal(2, handler.CallCount);
    }

    [Fact]
    public async Task HttpRequestException_TriggersRetry()
    {
        var handler = new MockHttpMessageHandler();
        var callCount = 0;
        handler.SetDefaultHandler(_ =>
        {
            Interlocked.Increment(ref callCount);
            if (callCount == 1)
                throw new HttpRequestException("Connection refused");

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"id":1,"name":"ok"}""", Encoding.UTF8, "application/json")
            };
        });

        var factory = new MockHttpClientFactory(handler);
        var service = new PollkyService(factory, new NoDelayRetryPolicy());

        var requests = new[] { new PollkyRequest<TestDto> { Id = "r1", Url = "http://api.test/data" } };
        var results = (await service.PollAsync(requests, maxAttempts: 3)).ToList();

        Assert.True(results[0].Success);
        Assert.True(callCount >= 2);
    }

    [Fact]
    public async Task AllRetriesExhausted_ReturnsError()
    {
        var (service, handler) = CreateService();
        handler.SetDefaultHandler(_ => new HttpResponseMessage(HttpStatusCode.InternalServerError)
        {
            Content = new StringContent("server error", Encoding.UTF8, "text/plain")
        });

        var requests = new[] { new PollkyRequest<TestDto> { Id = "r1", Url = "http://api.test/fail" } };
        var results = (await service.PollAsync(requests, maxAttempts: 2)).ToList();

        Assert.False(results[0].Success);
        Assert.Contains("500", results[0].Error!);
        Assert.Equal(2, handler.CallCount);
    }

    // ── Non-retryable errors ────────────────────────────────────

    [Fact]
    public async Task ClientError404_DoesNotRetry()
    {
        var (service, handler) = CreateService();
        handler.EnqueueResponse(HttpStatusCode.NotFound, "Not Found");

        var requests = new[] { new PollkyRequest<TestDto> { Id = "r1", Url = "http://api.test/missing" } };
        var results = (await service.PollAsync(requests, maxAttempts: 3)).ToList();

        Assert.False(results[0].Success);
        Assert.Contains("404", results[0].Error!);
        Assert.Equal(1, handler.CallCount);
    }

    [Fact]
    public async Task UnexpectedException_DoesNotRetry()
    {
        var handler = new MockHttpMessageHandler();
        handler.SetDefaultHandler(_ => throw new InvalidOperationException("boom"));

        var factory = new MockHttpClientFactory(handler);
        var service = new PollkyService(factory, new NoDelayRetryPolicy());

        var requests = new[] { new PollkyRequest<TestDto> { Id = "r1", Url = "http://api.test/data" } };
        var results = (await service.PollAsync(requests, maxAttempts: 3)).ToList();

        Assert.False(results[0].Success);
        Assert.Contains("boom", results[0].Error!);
        Assert.Equal(1, handler.CallCount);
    }

    // ── Input validation ────────────────────────────────────────

    [Fact]
    public async Task NullRequests_ThrowsArgumentNullException()
    {
        var (service, _) = CreateService();

        await Assert.ThrowsAsync<ArgumentNullException>(
            () => service.PollAsync<TestDto>(null!, maxAttempts: 1));
    }

    [Fact]
    public async Task EmptyUrl_ReturnsErrorResult()
    {
        var (service, _) = CreateService();
        var requests = new[] { new PollkyRequest<TestDto> { Id = "r1", Url = "" } };

        var results = (await service.PollAsync(requests, maxAttempts: 1)).ToList();

        Assert.False(results[0].Success);
        Assert.Contains("Url is required", results[0].Error!);
    }

    [Fact]
    public async Task MaxAttemptsLessThanOne_Throws()
    {
        var (service, _) = CreateService();
        var requests = new[] { new PollkyRequest<TestDto> { Url = "http://api.test" } };

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
            () => service.PollAsync(requests, maxAttempts: 0));
    }

    [Fact]
    public async Task MaxConcurrencyLessThanOne_Throws()
    {
        var (service, _) = CreateService();
        var requests = new[] { new PollkyRequest<TestDto> { Url = "http://api.test" } };

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
            () => service.PollAsync(requests, maxAttempts: 1, maxConcurrency: 0));
    }

    // ── Request building ────────────────────────────────────────

    [Fact]
    public async Task CustomHeaders_AreIncludedInRequest()
    {
        var (service, handler) = CreateService();
        handler.EnqueueResponse(HttpStatusCode.OK, """{"id":1,"name":"test"}""");

        var requests = new[]
        {
            new PollkyRequest<TestDto>
            {
                Url = "http://api.test/data",
                Headers = new Dictionary<string, string> { ["X-Custom"] = "hello" }
            }
        };

        await service.PollAsync(requests, maxAttempts: 1);

        var captured = handler.CapturedRequests.Single();
        Assert.True(captured.Headers.ContainsKey("X-Custom"));
        Assert.Equal("hello", captured.Headers["X-Custom"]);
    }

    [Fact]
    public async Task PostWithJsonBody_SerializesCorrectly()
    {
        var (service, handler) = CreateService();
        handler.EnqueueResponse(HttpStatusCode.OK, """{"id":1,"name":"created"}""");

        var body = new { foo = "bar", num = 42 };
        var requests = new[]
        {
            new PollkyRequest<TestDto>
            {
                Url = "http://api.test/create",
                Method = HttpMethod.Post,
                Body = body
            }
        };

        await service.PollAsync(requests, maxAttempts: 1);

        var captured = handler.CapturedRequests.Single();
        Assert.Equal(HttpMethod.Post, captured.Method);
        Assert.Contains("bar", captured.Body!);
        Assert.Contains("42", captured.Body!);
    }

    [Fact]
    public async Task CustomResponseParser_IsInvoked()
    {
        var (service, handler) = CreateService();
        handler.EnqueueResponse(HttpStatusCode.OK, "this-is-not-json");

        var requests = new[]
        {
            new PollkyRequest<string>
            {
                Id = "r1",
                Url = "http://api.test/raw",
                ResponseParser = async (resp, ct) => await resp.Content.ReadAsStringAsync(ct)
            }
        };

        var results = (await service.PollAsync(requests, maxAttempts: 1)).ToList();

        Assert.True(results[0].Success);
        Assert.Equal("this-is-not-json", results[0].Data);
    }

    // ── Cancellation ────────────────────────────────────────────

    [Fact]
    public async Task CancellationToken_AlreadyCancelled_Throws()
    {
        var (service, _) = CreateService();
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var requests = new[] { new PollkyRequest<TestDto> { Url = "http://api.test/data" } };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => service.PollAsync(requests, maxAttempts: 1, cancellationToken: cts.Token));
    }

    // ── HttpContent disposal fix ─────────────────────────────────

    [Fact]
    public async Task HttpContentBody_RetriedSafely_WithoutDisposalError()
    {
        var (service, handler) = CreateService();
        handler.EnqueueResponse(HttpStatusCode.InternalServerError);
        handler.EnqueueResponse(HttpStatusCode.OK, """{"id":1,"name":"ok"}""");

        var content = new StringContent("""{"test":"data"}""", Encoding.UTF8, "application/json");
        var requests = new[]
        {
            new PollkyRequest<TestDto>
            {
                Id = "r1",
                Url = "http://api.test/data",
                Method = HttpMethod.Post,
                Body = content
            }
        };

        var results = (await service.PollAsync(requests, maxAttempts: 3)).ToList();

        Assert.True(results[0].Success);
        Assert.Equal(2, handler.CallCount);
    }

    // ── Null deserialization ─────────────────────────────────────

    [Fact]
    public async Task NullDeserialization_ReturnsErrorResult()
    {
        var (service, handler) = CreateService();
        handler.EnqueueResponse(HttpStatusCode.OK, "null");

        var requests = new[] { new PollkyRequest<TestDto> { Id = "r1", Url = "http://api.test/data" } };
        var results = (await service.PollAsync(requests, maxAttempts: 1)).ToList();

        Assert.False(results[0].Success);
        Assert.Contains("null", results[0].Error!, StringComparison.OrdinalIgnoreCase);
    }

    // ── Custom retry policy ─────────────────────────────────────

    [Fact]
    public async Task CustomRetryPolicy_NeverRetry_ReturnsErrorImmediately()
    {
        var (service, handler) = CreateService(retryPolicy: new NeverRetryPolicy());
        handler.SetDefaultHandler(_ => new HttpResponseMessage(HttpStatusCode.InternalServerError)
        {
            Content = new StringContent("error", Encoding.UTF8, "text/plain")
        });

        var requests = new[] { new PollkyRequest<TestDto> { Id = "r1", Url = "http://api.test/fail" } };
        var results = (await service.PollAsync(requests, maxAttempts: 3)).ToList();

        Assert.False(results[0].Success);
        Assert.Contains("500", results[0].Error!);
        Assert.Equal(1, handler.CallCount); // No retries despite maxAttempts: 3
    }
}
