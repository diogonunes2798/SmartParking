using System.Text.Json;
using FluentValidation;
using Parking.Api.Validation;
using Parking.Application.Ingestion;

namespace Parking.Api.Features.Occupancy;

/// <summary>
/// Shape rules of spec section 8: the five required fields, the type, an instant with an offset
/// no later than the clock plus <see cref="IngestionSettings.MaxClockSkew"/> (an event far in the
/// future would freeze the slot, decision 3a), and an object as metadata.
/// </summary>
internal sealed class OccupancyEventRequestValidator : AbstractValidator<OccupancyEventRequest>
{
    public OccupancyEventRequestValidator(TimeProvider clock, IngestionSettings settings)
    {
        RuleFor(request => request.EventId).NotEmpty();
        RuleFor(request => request.SensorId).NotEmpty();
        RuleFor(request => request.SlotId).NotEmpty();
        RuleFor(request => request.Type)
            .NotEmpty()
            .Must(OccupancyEventTypes.IsKnown).WithMessage("'Type' must be 'occupied' or 'free'.");
        RuleFor(request => request.OccurredAt)
            .NotEmpty()
            .Must(text => OccurredAtFormat.TryParse(text, out _))
            .WithMessage("'Occurred At' must be an ISO 8601 instant with an offset, e.g. 2027-01-04T09:15:00Z.")
            .Must(text => !OccurredAtFormat.TryParse(text, out var instant) || instant <= clock.GetUtcNow() + settings.MaxClockSkew)
            .WithMessage("'Occurred At' is too far in the future.");
        RuleFor(request => request.SensorType).MaximumLength(64).WithoutNul();
        RuleFor(request => request.Metadata)
            .Must(metadata => metadata is null || metadata.Value.ValueKind == JsonValueKind.Object)
            .WithMessage("'Metadata' must be a JSON object.")
            .Must(metadata => metadata is not { ValueKind: JsonValueKind.Object } value || MetadataRules.IsStorable(value))
            .WithMessage("'Metadata' names must be unique and not start with '$'; numbers must fit a 64-bit integer or a finite double.");
    }
}
