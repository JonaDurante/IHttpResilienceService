using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Pollky.Controllers;
using Pollky.Models;
using Pollky.Test.Helpers;
using Xunit;

namespace Pollky.Test;

public class PollkyControllerTests
{
    private static PollkyController CreateController(StubPollkyService? stub = null)
    {
        stub ??= new StubPollkyService();
        var logger = NullLoggerFactory.Instance.CreateLogger<PollkyController>();
        return new PollkyController(stub, logger);
    }

    [Fact]
    public async Task Batch_NullPayload_ReturnsBadRequest()
    {
        var controller = CreateController();

        var result = await controller.Batch(null, CancellationToken.None);

        Assert.IsType<BadRequestObjectResult>(result);
    }

    [Fact]
    public async Task Batch_EmptyList_ReturnsBadRequest()
    {
        var controller = CreateController();

        var result = await controller.Batch(
            Array.Empty<BatchRequestDto>(), CancellationToken.None);

        Assert.IsType<BadRequestObjectResult>(result);
    }

    [Fact]
    public async Task Batch_ValidRequests_ReturnsOkWithResults()
    {
        var expected = new[]
        {
            new PollkyResult<JsonElement>
            {
                Id = "r1", Success = true, StatusCode = HttpStatusCode.OK
            }
        };
        var stub = new StubPollkyService { ResultToReturn = expected.AsEnumerable() };
        var controller = CreateController(stub);

        var requests = new[]
        {
            new BatchRequestDto { Id = "r1", Url = "http://api.test/data" }
        };

        var result = await controller.Batch(requests, CancellationToken.None);

        var okResult = Assert.IsType<OkObjectResult>(result);
        Assert.NotNull(okResult.Value);
    }
}
