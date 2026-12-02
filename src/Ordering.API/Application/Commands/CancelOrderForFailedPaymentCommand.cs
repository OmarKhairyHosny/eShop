namespace eShop.Ordering.API.Application.Commands;

/// <summary>
/// Cancels an Order because its payment failed. Raised by the system from an integration event,
/// so there is no Caller; <see cref="CancelOrderCommand"/> is the Caller-initiated cancel and is
/// restricted to the Order owner.
/// </summary>
public record CancelOrderForFailedPaymentCommand(int OrderNumber) : IRequest<bool>;
