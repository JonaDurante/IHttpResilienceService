# Pollky — HTTP Resilience API

Generic async HTTP gateway that executes outbound requests with **automatic retries**, **exponential back-off with jitter**, and **per-request correlation**. Multiple APIs can send batches of requests and receive individual success/error results after up to 3 retry attempts.

## Features

- **Batch execution** — send N requests in a single call; they run in parallel.
- **Automatic retries** — transient failures (5xx, 429) are retried with exponential back-off + jitter.
- **Concurrency control** — configurable `SemaphoreSlim` limits parallel outbound calls (default: 8).
- **Correlation** — each request carries an optional `Id` that is echoed back in the result so callers can match responses.
- **Pluggable retry policy** — implement `IRetryPolicy` to customize which status codes are retried and the delay strategy.
- **Swagger / OpenAPI** — interactive docs at `/swagger`.

## Project structure

```
IHttpResilienceService/          ← ASP.NET Core Web API (.NET 9)
├── Controllers/
│   └── PollkyController.cs      ← POST /api/pollky/batch
├── Model/
│   ├── BatchDtos.cs             ← Concrete DTOs for Swagger
│   ├── PollkyRequest<T>.cs      ← Generic request model
│   └── PollkyResult<T>.cs       ← Generic result model
├── Service/
│   ├── Interface/
│   │   ├── IPollkyService.cs    ← Core service contract
│   │   └── IRetryPolicy.cs      ← Retry strategy contract
│   └── Imp/
│       ├── PollkyService.cs     ← Retry loop, body prep, HTTP building
│       └── DefaultRetryPolicy.cs← Exp. backoff + jitter
├── Statics/
│   └── ServiceCollectionExtensions.cs  ← builder.Services.AddPollky()
└── Program.cs

Pollky.Tests/                    ← xUnit test project
├── Helpers/TestInfrastructure.cs
├── PollkyServiceTests.cs        ← 20 service tests
└── PollkyControllerTests.cs     ← 3 controller tests
```

## Prerequisites

- [.NET 9 SDK](https://dotnet.microsoft.com/download/dotnet/9.0)

## Quick start

```bash
# restore & run
dotnet run --project IHttpResilienceService/IHttpResilienceService.csproj

# open Swagger UI
# http://localhost:5278/swagger
```

## API usage

### `POST /api/pollky/batch`

Send one or more outbound HTTP requests. Each is retried up to 3 times on transient failures.

**Request body** — array of objects:

| Field       | Type                | Required | Default            | Description                              |
|-------------|---------------------|----------|--------------------|------------------------------------------|
| `id`        | `string`            | No       | `null`             | Correlation id echoed back in the result |
| `url`       | `string`            | **Yes**  | —                  | Absolute URL of the target API           |
| `method`    | `string`            | No       | `"GET"`            | HTTP method                              |
| `body`      | `object`            | No       | `null`             | Request body (serialized as JSON)        |
| `mediaType` | `string`            | No       | `"application/json"`| Content-Type for the body               |
| `headers`   | `map<string,string>`| No       | `null`             | Extra HTTP headers                       |

**Example — call two APIs in one batch:**

```bash
curl -X POST http://localhost:5278/api/pollky/batch \
  -H "Content-Type: application/json" \
  -d '[
    {
      "id": "users",
      "url": "https://jsonplaceholder.typicode.com/users/1"
    },
    {
      "id": "create-post",
      "url": "https://jsonplaceholder.typicode.com/posts",
      "method": "POST",
      "body": { "title": "hello", "body": "world", "userId": 1 }
    }
  ]'
```

**Response** (`200 OK`) — one result per request:

```json
[
  {
    "id": "users",
    "success": true,
    "data": { "id": 1, "name": "Leanne Graham", "..." : "..." },
    "error": null,
    "statusCode": 200
  },
  {
    "id": "create-post",
    "success": true,
    "data": { "id": 101, "title": "hello", "body": "world", "userId": 1 },
    "error": null,
    "statusCode": 201
  }
]
```

When a request fails after all retries:

```json
{
  "id": "broken-api",
  "success": false,
  "data": null,
  "error": "HTTP 503 Service Unavailable: ...",
  "statusCode": 503
}
```

## Programmatic usage (as a library)

If another service in the same solution needs Pollky directly:

```csharp
// Program.cs or Startup
builder.Services.AddPollky();

// Inject into any service
public class MyService(IPollkyService pollky)
{
    public async Task<Order?> GetOrderAsync(string orderId, CancellationToken ct)
    {
        var requests = new[]
        {
            new PollkyRequest<Order>
            {
                Id = orderId,
                Url = $"https://orders-api.internal/v1/orders/{orderId}"
            }
        };

        var results = await pollky.PollAsync(requests, cancellationToken: ct);
        var result = results.First();

        return result.Success ? result.Data : null;
    }
}
```

## Retry policy

The default policy (`DefaultRetryPolicy`) retries on:
- **5xx** server errors
- **429** Too Many Requests

With **exponential back-off + jitter**: `2^(attempt-1) × 500ms + random(0–300ms)`.

### Custom policy

Implement `IRetryPolicy` and pass it at registration:

```csharp
public class AggressiveRetryPolicy : IRetryPolicy
{
    public bool IsRetryableStatusCode(HttpStatusCode status) =>
        (int)status >= 500 || status == HttpStatusCode.RequestTimeout;

    public Task WaitBeforeRetryAsync(int attempt, CancellationToken ct) =>
        Task.Delay(100 * attempt, ct); // linear 100ms, 200ms, 300ms
}

// Registration
builder.Services.AddPollky(retryPolicy: new AggressiveRetryPolicy());
```

## Tests

```bash
# run all 23 tests
dotnet test IHttpResilienceService.sln

# with code coverage
dotnet test Pollky.Tests/Pollky.Tests.csproj --collect:"XPlat Code Coverage"
```

**Coverage summary (latest):**

| Class              | Line coverage |
|--------------------|---------------|
| PollkyController   | 100%          |
| PollkyService      | 81.2%         |
| PollkyRequest / PollkyResult | 100% |
| **Total**          | **70.9%**     |

To generate an HTML coverage report:

```bash
dotnet tool install --global dotnet-reportgenerator-globaltool
reportgenerator \
  -reports:Pollky.Tests/TestResults/*/coverage.cobertura.xml \
  -targetdir:Pollky.Tests/TestResults/CoverageReport \
  -reporttypes:Html
```

Then open `Pollky.Tests/TestResults/CoverageReport/index.html`.

## Architecture decisions

- **Generic `IPollkyService.PollAsync<T>`** — callers define their own response type; the batch HTTP endpoint uses `JsonElement` for maximum flexibility.
- **`IRetryPolicy` (OCP/DIP)** — retry logic is decoupled from the service, making it extensible without modification and trivially testable.
- **Body pre-serialization** — request bodies are buffered to `byte[]` once before the retry loop, so `HttpContent` instances are never reused after disposal.
- **`SemaphoreSlim` concurrency** — prevents connection exhaustion when batches are large.
- **Singleton lifetime** — `PollkyService` and `IRetryPolicy` are stateless singletons for efficiency.
