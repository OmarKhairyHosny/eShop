namespace eShop.Ordering.API.Application.Queries;

public interface IOrderQueries
{
    Task<Order> GetOrderAsync(int id);

    Task<IEnumerable<OrderSummary>> GetOrdersFromUserAsync(string userId);

    /// <summary>
    /// Whether the Order exists and its owner is the Buyer with the given identity.
    /// False for a missing Order, another Buyer's Order, an Order with no Buyer and a missing identity.
    /// </summary>
    Task<bool> IsOrderOwnerAsync(int orderId, string callerIdentity);

}
