using System.Text.Json;
using FluentValidation;
using Parking.Api.Errors;

namespace Parking.Api.Validation;

/// <summary>
/// One endpoint filter factory on the API group: it validates every parameter that has a
/// registered FluentValidation validator and answers 400 <c>validation-failed</c> with the
/// errors by field (camelCase). Endpoints without such parameters get no filter.
/// </summary>
internal static class RequestValidation
{
    public static EndpointFilterDelegate Create(EndpointFilterFactoryContext context, EndpointFilterDelegate next)
    {
        var validated = context.MethodInfo.GetParameters()
            .Select((parameter, index) => (Index: index, Validator: context.ApplicationServices
                .GetService(typeof(IValidator<>).MakeGenericType(parameter.ParameterType)) as IValidator))
            .Where(pair => pair.Validator is not null)
            .ToArray();

        if (validated.Length == 0)
        {
            return next;
        }

        return async invocation =>
        {
            foreach (var (index, validator) in validated)
            {
                if (invocation.Arguments[index] is not { } argument)
                {
                    continue;
                }

                var result = await validator!.ValidateAsync(
                    new ValidationContext<object>(argument), invocation.HttpContext.RequestAborted);
                if (!result.IsValid)
                {
                    var errors = result.Errors
                        .GroupBy(failure => JsonNamingPolicy.CamelCase.ConvertName(failure.PropertyName), StringComparer.Ordinal)
                        .ToDictionary(group => group.Key, group => group.Select(failure => failure.ErrorMessage).ToArray(), StringComparer.Ordinal);
                    return TypedResults.ValidationProblem(
                        errors, extensions: new Dictionary<string, object?> { ["code"] = Domain.Common.ErrorCodes.ValidationFailed });
                }
            }

            return await next(invocation);
        };
    }
}
