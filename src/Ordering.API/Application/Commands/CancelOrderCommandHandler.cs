namespace eShop.Ordering.API.Application.Commands;

// Regular CommandHandler
public class CancelOrderCommandHandler : IRequestHandler<CancelOrderCommand, bool>
{
    private readonly IOrderRepository _orderRepository;
    private readonly IBuyerRepository _buyerRepository;
    private readonly IIdentityService _identityService;

    public CancelOrderCommandHandler(
        IOrderRepository orderRepository,
        IBuyerRepository buyerRepository,
        IIdentityService identityService)
    {
        _orderRepository = orderRepository;
        _buyerRepository = buyerRepository;
        _identityService = identityService;
    }

    /// <summary>
    /// Handler which processes the command when the Caller cancels an Order from the app.
    /// Only the Order owner may cancel: the command is refused, and nothing is saved, when the
    /// Caller is not the Order owner, when the Order has no Buyer, or when there is no Caller.
    /// </summary>
    /// <param name="command"></param>
    /// <returns></returns>
    public async Task<bool> Handle(CancelOrderCommand command, CancellationToken cancellationToken)
    {
        var orderToUpdate = await _orderRepository.GetAsync(command.OrderNumber);
        if (orderToUpdate == null)
        {
            return false;
        }

        var callerIdentity = _identityService.GetUserIdentity();
        if (string.IsNullOrEmpty(callerIdentity) || orderToUpdate.BuyerId is not int orderOwnerId)
        {
            return false;
        }

        var orderOwner = await _buyerRepository.FindByIdAsync(orderOwnerId);
        if (orderOwner is null || orderOwner.IdentityGuid != callerIdentity)
        {
            return false;
        }

        orderToUpdate.SetCancelledStatus();
        return await _orderRepository.UnitOfWork.SaveEntitiesAsync(cancellationToken);
    }
}


// Use for Idempotency in Command process
public class CancelOrderIdentifiedCommandHandler : IdentifiedCommandHandler<CancelOrderCommand, bool>
{
    public CancelOrderIdentifiedCommandHandler(
        IMediator mediator,
        IRequestManager requestManager,
        ILogger<IdentifiedCommandHandler<CancelOrderCommand, bool>> logger)
        : base(mediator, requestManager, logger)
    {
    }

    protected override bool CreateResultForDuplicateRequest()
    {
        return true; // Ignore duplicate requests for processing order.
    }
}
