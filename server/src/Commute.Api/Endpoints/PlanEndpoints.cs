using System.Text.Json;
using Commute.Core.Contracts;
using Commute.Core.Planning;
using Commute.Infrastructure.Transit;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Commute.Api.Endpoints;

/// <summary>The multi-stop planner. Its JSON is defined in Commute.Core/Contracts, and shared with the frontend.</summary>
public static class PlanEndpoints
{
    /// <summary>Far more than the largest valid request.</summary>
    private const int MaxRequestBytes = 100_000;

    public static RouteGroupBuilder MapPlanEndpoints(this RouteGroupBuilder group)
    {
        group.MapPost("/plan", PlanAsync).WithMetadata(new RequestSizeLimit(MaxRequestBytes));
        return group;
    }

    private static async Task<Results<JsonHttpResult<PlanWithAlternatives>, BadRequest<ErrorResponse>>> PlanAsync(
        HttpRequest request,
        TripPlanner planner,
        TimetableProvider timetables,
        CancellationToken cancellationToken)
    {
        // Read here instead of by the framework, so that a malformed body gets the same kind of error as a bad value
        PlanRequest? body;
        try
        {
            body = await JsonSerializer.DeserializeAsync<PlanRequest>(request.Body, ContractJson.Options, cancellationToken);
        }
        catch (JsonException exception)
        {
            return BadRequest(exception.Path is { Length: > 2 } path
                ? $"{path[2..]} is missing a required field or not valid."
                : "The request must be JSON like { \"constraints\": { \"stops\": [{ \"name\": \"Union Station\" }] } }.");
        }

        if (body is null)
        {
            return BadRequest("constraints is missing.");
        }

        return PlanInput.TryRead(body.Constraints, out var error) is { } input
            ? TypedResults.Json(await planner.PlanAsync(input, timetables.Current, cancellationToken), ContractJson.Options)
            : BadRequest(error!);
    }

    private static BadRequest<ErrorResponse> BadRequest(string error) => TypedResults.BadRequest(new ErrorResponse(error));
}

internal sealed record RequestSizeLimit(long? MaxRequestBodySize) : Microsoft.AspNetCore.Http.Metadata.IRequestSizeLimitMetadata;
