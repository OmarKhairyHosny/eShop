namespace eShop.Ordering.API.Extensions;

internal static partial class OrderingApiTrace
{
    [LoggerMessage(EventId = 1, EventName = "OrderStatusUpdated", Level = LogLevel.Trace, Message = "Order with Id: {OrderId} has been successfully updated to status {Status}")]
    public static partial void LogOrderStatusUpdated(ILogger logger, int orderId, OrderStatus status);

    [LoggerMessage(EventId = 2, EventName = "PaymentMethodUpdated", Level = LogLevel.Trace, Message = "Order with Id: {OrderId} has been successfully updated with a payment method {PaymentMethod} ({Id})")]
    public static partial void LogOrderPaymentMethodUpdated(ILogger logger, int orderId, string paymentMethod, int id);

    [LoggerMessage(EventId = 3, EventName = "BuyerAndPaymentValidatedOrUpdated", Level = LogLevel.Trace, Message = "Buyer {BuyerId} and related payment method were validated or updated for order Id: {OrderId}.")]
    public static partial void LogOrderBuyerAndPaymentValidatedOrUpdated(ILogger logger, int buyerId, int orderId);

    // Security signals. The owner-scoped lookup found no Order owned by the Caller, or the Caller
    // reached the handler guard without being the Order owner. Only the Caller's sub and the
    // Order ID are logged: never Order contents or the address.
    [LoggerMessage(EventId = 4, EventName = "GetOrderDenied", Level = LogLevel.Warning, Message = "Get denied: no Order {OrderId} owned by Caller {CallerSub}")]
    public static partial void LogGetOrderDenied(ILogger logger, string callerSub, int orderId);

    [LoggerMessage(EventId = 5, EventName = "CancelOrderDenied", Level = LogLevel.Warning, Message = "Cancel denied: no Order {OrderId} owned by Caller {CallerSub}")]
    public static partial void LogCancelOrderDenied(ILogger logger, string callerSub, int orderId);

    [LoggerMessage(EventId = 6, EventName = "CancelDeniedCallerIsNotOrderOwner", Level = LogLevel.Warning, Message = "Cancel denied: Caller {CallerSub} is not the Order owner of Order {OrderId}")]
    public static partial void LogCancelDeniedCallerIsNotOrderOwner(ILogger logger, string callerSub, int orderId);
}
