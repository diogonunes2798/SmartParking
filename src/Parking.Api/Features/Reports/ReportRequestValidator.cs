using FluentValidation;
using Parking.Application.Analytics;

namespace Parking.Api.Features.Reports;

internal sealed class ReportRequestValidator : AbstractValidator<ReportRequest>
{
    private const string UtcMessage = "'{PropertyName}' is required, as a UTC instant such as 2027-04-01T00:00:00Z.";

    public ReportRequestValidator()
    {
        RuleFor(request => request.From).Must(text => ReportParameters.TryUtc(text, out _)).WithMessage(UtcMessage);
        RuleFor(request => request.To).Must(text => ReportParameters.TryUtc(text, out _)).WithMessage(UtcMessage);
        RuleFor(request => request.Granularity)
            .Must(text => ReportParameters.TryName<ReportGranularity>(text, out _))
            .WithMessage("'granularity' is required: hour, day, week or month.");
        RuleFor(request => request.GroupBy)
            .Must(text => ReportParameters.TryName<ReportGroupBy>(text, out _))
            .WithMessage("'groupBy' is required: slot, park, zone or vehicleType.");
        RuleFor(request => request.Format)
            .Must(text => text is null || text.Equals("json", StringComparison.OrdinalIgnoreCase) || text.Equals("csv", StringComparison.OrdinalIgnoreCase))
            .WithMessage("'format' is json or csv.");

        RuleFor(request => request).Custom((request, context) =>
        {
            if (!ReportParameters.TryName<ReportGranularity>(request.Granularity, out var granularity))
            {
                return;
            }

            var hasFrom = ReportParameters.TryUtc(request.From, out var from);
            var hasTo = ReportParameters.TryUtc(request.To, out var to);
            if (hasFrom && !ReportParameters.StartsPeriod(from, granularity))
            {
                context.AddFailure(nameof(ReportRequest.From), "'from' must be the start of a period of the granularity (UTC).");
            }

            if (hasTo && !ReportParameters.StartsPeriod(to, granularity))
            {
                context.AddFailure(nameof(ReportRequest.To), "'to' must be the start of a period of the granularity (UTC).");
            }

            if (hasFrom && hasTo && to <= from)
            {
                context.AddFailure(nameof(ReportRequest.To), "'to' must be later than 'from'.");
            }
        });
    }
}
