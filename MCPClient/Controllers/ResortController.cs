using ALG.AI.Agentic.Core;
using MCPClient.API.Interfaces;
using MCPClient.API.Models.Resort;
using MCPClient.API.Services;
using MCPClient.API.Services.Resort;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MCPClient.API.Controllers;

/// <summary>
/// A resort's details for the detail panel (spec 0006 §4.1). The status is in the body, HTTP 200,
/// like every other endpoint here (CommonResponse).
/// </summary>
[Route("shellyagent/resort")]
[ApiController]
public sealed class ResortController : ControllerBase
{
    private readonly IResortDetailsService _resortDetails;
    private readonly IResortQuestionService _questions;
    private readonly ILogger<ResortController> _logger;

    public ResortController(IResortDetailsService resortDetails, IResortQuestionService questions, ILogger<ResortController> logger)
    {
        _resortDetails = resortDetails;
        _questions = questions;
        _logger = logger;
    }

    /// <summary>The resort's photos. Slow the first time (the image tool asks a model to pick them), then cached.</summary>
    [HttpGet("{hotelCode}/images")]
    [AllowAnonymous]
    public async Task<CommonResponse> GetImages(string hotelCode, [FromQuery] string? destinationCode, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(hotelCode) || string.IsNullOrWhiteSpace(destinationCode))
        {
            return new CommonResponse { Status = StatusCodes.Status400BadRequest, ErrorMessage = "Hotel code and destination code are required." };
        }

        try
        {
            var images = await _resortDetails.GetImagesAsync(hotelCode, destinationCode, cancellationToken);

            return images.Count == 0
                ? new CommonResponse { Status = StatusCodes.Status404NotFound, ErrorMessage = "No photos found for this resort." }
                : new CommonResponse { Data = images };
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new CommonResponse { Status = StatusCodes.Status499ClientClosedRequest, ErrorMessage = "Request was cancelled." };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Resort photos failed. HotelCode={HotelCode}", LogSafe.Clean(hotelCode));
            return new CommonResponse { Status = StatusCodes.Status500InternalServerError, ErrorMessage = "Resort photos could not be loaded." };
        }
    }

    /// <summary>"Ask Shelly about this resort": an answer from this resort's details only.</summary>
    [HttpPost("{hotelCode}/ask")]
    [AllowAnonymous]
    public async Task<CommonResponse> Ask(string hotelCode, [FromBody] ResortQuestion request, CancellationToken cancellationToken)
    {
        var question = ResortQuestions.Normalise(request?.Question);

        if (string.IsNullOrWhiteSpace(hotelCode) || question is null)
        {
            return new CommonResponse { Status = StatusCodes.Status400BadRequest, ErrorMessage = "Hotel code and question are required." };
        }

        try
        {
            var answer = await _questions.AskAsync(hotelCode, request!.DestinationCode, question, cancellationToken);

            return answer is null
                ? new CommonResponse { Status = StatusCodes.Status404NotFound, ErrorMessage = "Resort details not found." }
                : new CommonResponse { Data = answer };
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new CommonResponse { Status = StatusCodes.Status499ClientClosedRequest, ErrorMessage = "Request was cancelled." };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Resort question failed. HotelCode={HotelCode}", LogSafe.Clean(hotelCode));
            return new CommonResponse { Status = StatusCodes.Status500InternalServerError, ErrorMessage = ResortQuestionService.NoAnswer };
        }
    }

    [HttpGet("{hotelCode}")]
    [AllowAnonymous]
    public async Task<CommonResponse> GetResort(string hotelCode, [FromQuery] string? destinationCode, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(hotelCode))
        {
            return new CommonResponse { Status = StatusCodes.Status400BadRequest, ErrorMessage = "Hotel code is required." };
        }

        try
        {
            var details = await _resortDetails.GetAsync(hotelCode, destinationCode, cancellationToken);

            return details is null
                ? new CommonResponse { Status = StatusCodes.Status404NotFound, ErrorMessage = "Resort details not found." }
                : new CommonResponse { Data = details };
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new CommonResponse { Status = StatusCodes.Status499ClientClosedRequest, ErrorMessage = "Request was cancelled." };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Resort details failed. HotelCode={HotelCode}", LogSafe.Clean(hotelCode));
            return new CommonResponse { Status = StatusCodes.Status500InternalServerError, ErrorMessage = "Resort details could not be loaded." };
        }
    }
}
