namespace Parking.Api.Features.Sessions;

/// <summary>Body of POST /sessions/{id}/close. With a payment method, the session is paid in the same command (Q2).</summary>
internal sealed record CloseSessionRequest(Guid? PaymentMethodId);
