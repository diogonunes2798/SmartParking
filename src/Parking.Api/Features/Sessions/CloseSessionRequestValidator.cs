using FluentValidation;

namespace Parking.Api.Features.Sessions;

internal sealed class CloseSessionRequestValidator : AbstractValidator<CloseSessionRequest>
{
    public CloseSessionRequestValidator() =>
        RuleFor(request => request.PaymentMethodId).NotEqual(Guid.Empty).When(request => request.PaymentMethodId is not null);
}
