using Microsoft.AspNetCore.Mvc;
using Pollky.Models;
using Pollky.Services;
using System.Text.Json;

namespace Pollky.Controllers;

/// <summary>
/// Executes outbound HTTP requests with automatic retries and exponential back-off.
/// </summary>
[ApiController]
[Route("api/[controller]")]
[Produces("application/json")]
public class PollkyController : ControllerBase
{
    private readonly IPollkyService _pollkyService;
    private readonly ILogger<PollkyController> _logger;

    public PollkyController(IPollkyService pollkyService, ILogger<PollkyController> logger)
    {
        _pollkyService = pollkyService;
        _logger = logger;
    }

    /// <summary>
    /// Sends one or more HTTP requests in parallel. Each request is retried
    /// up to 3 times on transient failures (5xx / 429) with exponential back-off.
    /// </summary>
    /// <param name="dtos">The batch of outbound requests.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>One result per request, preserving the caller-supplied <c>Id</c>.</returns>
    /// <response code="200">All requests executed (check each result's <c>Success</c> flag).</response>
    /// <response code="400">Payload is null or empty.</response>
    [HttpPost("batch")]
    [ProducesResponseType(typeof(IEnumerable<BatchResultDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> Batch(
        [FromBody] IEnumerable<BatchRequestDto>? dtos,
        CancellationToken ct)
    {
        if (dtos is null)
        {
            _logger.LogWarning("Batch called with null requests");
            return BadRequest("Requests payload is required.");
        }

        var dtoList = dtos.ToList();
        if (dtoList.Count == 0)
        {
            _logger.LogWarning("Batch called with empty requests array");
            return BadRequest("At least one request is required.");
        }

        // Map concrete DTOs → generic PollkyRequest<JsonElement>
        var requests = dtoList.Select(d => new PollkyRequest<JsonElement>
        {
            Id = d.Id,
            Url = d.Url,
            Method = new HttpMethod(d.Method),
            Body = d.Body,
            MediaType = d.MediaType,
            Headers = d.Headers
        }).ToList();

        var results = await _pollkyService.PollAsync(
            requests, maxAttempts: 3, maxConcurrency: 8, cancellationToken: ct);

        // Map back to concrete DTOs for a clean Swagger schema
        var response = results.Select(r => new BatchResultDto
        {
            Id = r.Id,
            Success = r.Success,
            Data = r.Data.ValueKind != JsonValueKind.Undefined ? r.Data : null,
            Error = r.Error,
            StatusCode = r.StatusCode.HasValue ? (int)r.StatusCode.Value : null
        });

        return Ok(response);
    }
}
