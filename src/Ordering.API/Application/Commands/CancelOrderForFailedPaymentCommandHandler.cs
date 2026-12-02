namespace eShop.Ordering.API.Application.Commands;

// Regular CommandHandler
public class CancelOrderForFailedPaymentCommandHandler : IRequestHandler<CancelOrderForFailedPaymentCommand, bool>
{
    private readonly IOrderRepository _orderRepository;

    public CancelOrderForFailedPaymentCommandHandler(IOrderRepository orderRepository)
    {
        _orderRepository = orderRepository;
    }

    /// <summary>
    /// Handler which processes the command when
    /// the payment service reports that the payment failed
    /// </summary>
    /// <param name="command"></param>
    /// <returns></returns>
    public async Task<bool> Handle(CancelOrderForFailedPaymentCommand command, CancellationToken cancellationToken)
    {
        var orderToUpdate = await _orderRepository.GetAsync(command.OrderNumber);
        if (orderToUpdate == null)
        {
            return false;
        }

        orderToUpdate.SetCancelledStatus();
        return await _orderRepository.UnitOfWork.SaveEntitiesAsync(cancellationToken);
    }
}
