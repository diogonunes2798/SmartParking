using FluentValidation;

namespace Parking.Api.Features.Sessions;

internal sealed class PaySessionRequestValidator : AbstractValidator<PaySessionRequest>
{
    public PaySessionRequestValidator() => RuleFor(request => request.PaymentMethodId).NotEmpty();
}
