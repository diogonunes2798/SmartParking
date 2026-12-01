using System.Text.Json;
using FluentValidation;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Parking.Api.Endpoints;
using Parking.Api.Errors;
using Parking.Api.Security;
using Parking.Application.Ingestion;

namespace Parking.Api.Features.Occupancy;

/// <summary>
/// RF-01, spec section 7.1 steps 1, 2 and 4 (Q8: a repeated eventId gets 200 duplicate). The body is read as bytes and deserialized here,
/// not bound by the framework, so malformed JSON and wrong types are recorded in rejected_events
/// like any other invalid event (A4).
/// </summary>
internal sealed class SubmitOccupancyEventEndpoint : IEndpoint
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public void Map(IEndpointRouteBuilder endpoints) =>
        endpoints.MapPost("/occupancy-events", HandleAsync)
            .RequireAuthorization(Roles.Sensor)
            .Accepts<OccupancyEventRequest>("application/json")
            .WithName("SubmitOccupancyEvent")
            .WithSummary("Accepts a sensor event (RF-01): 202 once stored on a majority of MongoDB nodes; 200 duplicate; 400 rejected and recorded; 503 not confirmed, retry.");

    private static async Task<Results<Accepted<OccupancyEventReceipt>, Ok<OccupancyEventReceipt>, ValidationProblem, ProblemHttpResult>> HandleAsync(
        HttpRequest request,
        [FromServices] IngestOccupancyEvent ingest,
        IValidator<OccupancyEventRequest> validator,
        IngestionSettings settings,
        TimeProvider clock,
        CancellationToken cancellationToken)
    {
        var receivedAt = clock.GetUtcNow();
        var body = await LimitedBody.ReadAsync(request.Body, settings.MaxBodyBytes, cancellationToken);
        var raw = body.ToRaw(settings.StoredBodyBytes, receivedAt);

        if (body.TooLarge(settings.MaxBodyBytes))
        {
            return await RejectAsync(ingest, raw, Error("body", $"The body exceeds {settings.MaxBodyBytes} bytes."), cancellationToken);
        }

        OccupancyEventRequest? parsed;
        try
        {
            parsed = JsonSerializer.Deserialize<OccupancyEventRequest>(body.Bytes, Json);
        }
        catch (JsonException exception)
        {
            return await RejectAsync(ingest, raw, Error(FieldOf(exception.Path), "The value is malformed or has the wrong type."), cancellationToken);
        }

        if (parsed is null)
        {
            return await RejectAsync(ingest, raw, Error("body", "The body must be a JSON object."), cancellationToken);
        }

        var validation = await validator.ValidateAsync(parsed, cancellationToken);
        if (!validation.IsValid)
        {
            var errors = validation.Errors
                .GroupBy(failure => JsonNamingPolicy.CamelCase.ConvertName(failure.PropertyName), StringComparer.Ordinal)
                .ToDictionary(group => group.Key, group => group.Select(failure => failure.ErrorMessage).ToArray(), StringComparer.Ordinal);
            return await RejectAsync(ingest, raw, errors, cancellationToken);
        }

        // The validator accepted the instant, so it parses.
        _ = OccurredAtFormat.TryParse(parsed.OccurredAt, out var occurredAt);
        var input = new OccupancyEventInput(
            parsed.EventId!.Value,
            parsed.SensorId!.Value,
            parsed.SlotId!.Value,
            parsed.Type!,
            occurredAt,
            parsed.SensorType,
            parsed.Metadata?.GetRawText());

        return await ingest.HandleAsync(input, raw, cancellationToken) switch
        {
            IngestionStatus.Accepted => TypedResults.Accepted((string?)null, OccupancyEventReceipt.Accepted(input.EventId)),
            IngestionStatus.Duplicate => TypedResults.Ok(OccupancyEventReceipt.Duplicate(input.EventId)),
            IngestionStatus.UnknownSlot => Problems.BadRequest(IngestionErrors.UnknownSlot, "The slot is unknown."),
            IngestionStatus.SensorNotActive => Problems.BadRequest(IngestionErrors.SensorNotActive, "The sensor is not the active sensor of the slot."),
            IngestionStatus.Unavailable => Problems.ServiceUnavailable(IngestionErrors.Unavailable, "The event could not be stored; retry later."),
            var other => throw new InvalidOperationException($"Unexpected ingestion status {other}."),
        };
    }

    private static async Task<ValidationProblem> RejectAsync(
        IngestOccupancyEvent ingest, RawSubmission raw, Dictionary<string, string[]> errors, CancellationToken cancellationToken)
    {
        await ingest.RejectAsync(raw, Domain.Common.ErrorCodes.ValidationFailed, errors, cancellationToken);
        return TypedResults.ValidationProblem(
            errors, extensions: new Dictionary<string, object?> { ["code"] = Domain.Common.ErrorCodes.ValidationFailed });
    }

    /// <summary>The top-level field a <see cref="JsonException"/> points at (<c>$.eventId</c> to <c>eventId</c>).</summary>
    private static string FieldOf(string? path) =>
        path is { Length: > 2 } && path.StartsWith("$.", StringComparison.Ordinal)
            ? path[2..].Split('.', '[')[0]
            : "body";

    private static Dictionary<string, string[]> Error(string field, string message) =>
        new(StringComparer.Ordinal) { [field] = [message] };
}
