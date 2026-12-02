using Microsoft.AspNetCore.Http.HttpResults;
using Parking.Api.Errors;
using Parking.Domain.Common;

namespace Parking.Api.Features.Reports;

internal static class ReportProblems
{
    public static ProblemHttpResult TooLarge(int maxRows) => Problems.BadRequest(
        Domain.Common.ErrorCodes.ValidationFailed, $"The report has more than {maxRows} rows; ask for a shorter range or a coarser grouping.");
}
