using Pollky.Models;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace Pollky.Services;

public sealed class PollkyService : IPollkyService
{
    private const string ClientName = "pollky";
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly IRetryPolicy _retryPolicy;
    private readonly JsonSerializerOptions _jsonOptions;
    private readonly ILogger<PollkyService>? _logger;

    public PollkyService(
        IHttpClientFactory httpClientFactory,
        IRetryPolicy retryPolicy,
        JsonSerializerOptions? jsonOptions = null,
        ILogger<PollkyService>? logger = null)
    {
        _httpClientFactory = httpClientFactory ?? throw new ArgumentNullException(nameof(httpClientFactory));
        _retryPolicy = retryPolicy ?? throw new ArgumentNullException(nameof(retryPolicy));
        _jsonOptions = jsonOptions ?? new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
        _logger = logger;
    }

    public async Task<IEnumerable<PollkyResult<T>>> PollAsync<T>(
        IEnumerable<PollkyRequest<T>> requests,
        int maxAttempts = 3,
        int maxConcurrency = 8,
        CancellationToken cancellationToken = default)
    {
        if (requests == null) throw new ArgumentNullException(nameof(requests));
        if (maxAttempts < 1) throw new ArgumentOutOfRangeException(nameof(maxAttempts));
        if (maxConcurrency < 1) throw new ArgumentOutOfRangeException(nameof(maxConcurrency));

        using var semaphore = new SemaphoreSlim(maxConcurrency);
        var client = _httpClientFactory.CreateClient(ClientName);

        var tasks = requests.Select(async req =>
        {
            await semaphore.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                return await ExecuteWithRetries(req, client, maxAttempts, cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                semaphore.Release();
            }
        }).ToArray();

        return await Task.WhenAll(tasks).ConfigureAwait(false);
    }

    // ── Retry loop ──────────────────────────────────────────────

    private async Task<PollkyResult<T>> ExecuteWithRetries<T>(
        PollkyRequest<T> request, HttpClient client, int maxAttempts, CancellationToken ct)
    {
        if (request == null) throw new ArgumentNullException(nameof(request));
        if (string.IsNullOrWhiteSpace(request.Url))
        {
            return new PollkyResult<T> { Id = request.Id, Success = false, Error = "Request Url is required" };
        }

        // Pre-serialize the body once so each retry gets a fresh HttpContent
        // instance, avoiding ObjectDisposedException on retried HttpContent.
        var preparedBody = await PrepareBodyAsync(request, ct).ConfigureAwait(false);

        for (int attempt = 1; attempt <= maxAttempts; attempt++)
        {
            try
            {
                using var httpReq = BuildHttpRequestMessage(request, preparedBody);
                using var response = await client.SendAsync(httpReq, HttpCompletionOption.ResponseHeadersRead, ct)
                    .ConfigureAwait(false);

                if (response.IsSuccessStatusCode)
                    return await ReadSuccessResponse(request, response, ct).ConfigureAwait(false);

                if (_retryPolicy.IsRetryableStatusCode(response.StatusCode) && attempt < maxAttempts)
                {
                    _logger?.LogWarning(
                        "Transient HTTP {StatusCode} for {Url} attempt {Attempt}/{MaxAttempts}",
                        response.StatusCode, request.Url, attempt, maxAttempts);
                    await _retryPolicy.WaitBeforeRetryAsync(attempt, ct).ConfigureAwait(false);
                    continue;
                }

                var content = await SafeReadContent(response).ConfigureAwait(false);
                return new PollkyResult<T>
                {
                    Id = request.Id,
                    Success = false,
                    Error = $"HTTP {(int)response.StatusCode} {response.ReasonPhrase}: {content}",
                    StatusCode = response.StatusCode
                };
            }
            catch (OperationCanceledException oce) when (!ct.IsCancellationRequested)
            {
                _logger?.LogWarning(oce, "Request canceled/timeout for {Url} attempt {Attempt}", request.Url, attempt);
                if (attempt < maxAttempts)
                {
                    await _retryPolicy.WaitBeforeRetryAsync(attempt, ct).ConfigureAwait(false);
                    continue;
                }

                return new PollkyResult<T>
                {
                    Id = request.Id,
                    Success = false,
                    Error = $"Request canceled/timeout: {oce.Message}"
                };
            }
            catch (HttpRequestException hre)
            {
                _logger?.LogWarning(hre, "Network error for {Url} attempt {Attempt}", request.Url, attempt);
                if (attempt < maxAttempts)
                {
                    await _retryPolicy.WaitBeforeRetryAsync(attempt, ct).ConfigureAwait(false);
                    continue;
                }

                return new PollkyResult<T>
                {
                    Id = request.Id,
                    Success = false,
                    Error = $"Network error: {hre.Message}"
                };
            }
            catch (Exception ex)
            {
                _logger?.LogError(ex, "Unexpected error for {Url}", request.Url);
                return new PollkyResult<T>
                {
                    Id = request.Id,
                    Success = false,
                    Error = $"Unexpected error: {ex.Message}"
                };
            }
        }

        return new PollkyResult<T>
        {
            Id = request.Id,
            Success = false,
            Error = "Exhausted retry attempts"
        };
    }

    // ── Response reading ────────────────────────────────────────

    private async Task<PollkyResult<T>> ReadSuccessResponse<T>(
        PollkyRequest<T> request, HttpResponseMessage response, CancellationToken ct)
    {
        T? data = request.ResponseParser != null
            ? await request.ResponseParser(response, ct).ConfigureAwait(false)
            : await response.Content.ReadFromJsonAsync<T>(_jsonOptions, ct).ConfigureAwait(false);

        if (data is null)
        {
            return new PollkyResult<T>
            {
                Id = request.Id,
                Success = false,
                Error = "Response deserialized to null",
                StatusCode = response.StatusCode
            };
        }

        return new PollkyResult<T>
        {
            Id = request.Id,
            Success = true,
            Data = data,
            StatusCode = response.StatusCode
        };
    }

    private static async Task<string> SafeReadContent(HttpResponseMessage response)
    {
        try
        {
            return await response.Content.ReadAsStringAsync().ConfigureAwait(false);
        }
        catch
        {
            return string.Empty;
        }
    }

    // ── Body preparation (buffered once, safe across retries) ───

    private sealed record PreparedBody(byte[] Bytes, string MediaType, string? CharSet = null);

    private static async Task<PreparedBody?> PrepareBodyAsync<T>(
        PollkyRequest<T> request, CancellationToken ct)
    {
        if (request.Body is null)
            return null;

        if (request.Body is HttpContent hc)
        {
            var bytes = await hc.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
            var mediaType = hc.Headers.ContentType?.MediaType
                            ?? request.MediaType
                            ?? "application/octet-stream";
            var charSet = hc.Headers.ContentType?.CharSet;
            return new PreparedBody(bytes, mediaType, charSet);
        }

        var json = JsonSerializer.Serialize(request.Body);
        return new PreparedBody(
            Encoding.UTF8.GetBytes(json),
            request.MediaType ?? "application/json",
            "utf-8");
    }

    // ── HTTP message building ───────────────────────────────────

    private static HttpRequestMessage BuildHttpRequestMessage<T>(
        PollkyRequest<T> request, PreparedBody? body)
    {
        var message = new HttpRequestMessage(request.Method, request.Url);

        if (body != null)
        {
            message.Content = new ByteArrayContent(body.Bytes);
            var contentType = new MediaTypeHeaderValue(body.MediaType);
            if (body.CharSet != null)
                contentType.CharSet = body.CharSet;
            message.Content.Headers.ContentType = contentType;
        }

        if (request.Headers != null)
        {
            foreach (var h in request.Headers)
            {
                if (!message.Headers.TryAddWithoutValidation(h.Key, h.Value) && message.Content != null)
                {
                    message.Content.Headers.TryAddWithoutValidation(h.Key, h.Value);
                }
            }
        }

        return message;
    }
}
