using Microsoft.AspNetCore.Http.HttpResults;
using Order = eShop.Ordering.API.Application.Queries.Order;

public static class OrdersApi
{
    public static RouteGroupBuilder MapOrdersApiV1(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("api/orders").HasApiVersion(1.0);

        api.MapPut("/cancel", CancelOrderAsync);
        api.MapPut("/ship", ShipOrderAsync)
            .RequireAuthorization(OrderingPolicies.Administrator);
        api.MapGet("{orderId:int}", GetOrderAsync);
        api.MapGet("/", GetOrdersByUserAsync);
        api.MapPost("/draft", CreateOrderDraftAsync);
        api.MapPost("/", CreateOrderAsync);

        return api;
    }

    public static async Task<Results<Ok, BadRequest<string>, NotFound, ProblemHttpResult>> CancelOrderAsync(
        [FromHeader(Name = "x-requestid")] Guid requestId,
        CancelOrderCommand command,
        [AsParameters] OrderServices services)
    {
        if (requestId == Guid.Empty)
        {
            return TypedResults.BadRequest("Empty GUID is not valid for request ID");
        }

        // Only the Order owner may cancel. This runs before the command is dispatched so a denied
        // cancel never reaches the idempotency table, where a replay would be answered with 200.
        // A missing Order and another Buyer's Order are deliberately indistinguishable.
        var callerIdentity = services.IdentityService.GetUserIdentity();
        if (!await services.Queries.IsOrderOwnerAsync(command.OrderNumber, callerIdentity))
        {
            LogCancelDenied(services.Logger,callerIdentity, command.OrderNumber);
            return TypedResults.NotFound();
        }

        var requestCancelOrder = new IdentifiedCommand<CancelOrderCommand, bool>(command, requestId);

        services.Logger.LogInformation(
            "Sending command: {CommandName} - {IdProperty}: {CommandId} ({@Command})",
            requestCancelOrder.GetGenericTypeName(),
            nameof(requestCancelOrder.Command.OrderNumber),
            requestCancelOrder.Command.OrderNumber,
            requestCancelOrder);

        var commandResult = await services.Mediator.Send(requestCancelOrder);

        if (!commandResult)
        {
            return TypedResults.Problem(detail: "Cancel order failed to process.", statusCode: 500);
        }

        return TypedResults.Ok();
    }

    public static async Task<Results<Ok, BadRequest<string>, ProblemHttpResult>> ShipOrderAsync(
        [FromHeader(Name = "x-requestid")] Guid requestId,
        ShipOrderCommand command,
        [AsParameters] OrderServices services)
    {
        if (requestId == Guid.Empty)
        {
            return TypedResults.BadRequest("Empty GUID is not valid for request ID");
        }

        var requestShipOrder = new IdentifiedCommand<ShipOrderCommand, bool>(command, requestId);

        services.Logger.LogInformation(
            "Sending command: {CommandName} - {IdProperty}: {CommandId} ({@Command})",
            requestShipOrder.GetGenericTypeName(),
            nameof(requestShipOrder.Command.OrderNumber),
            requestShipOrder.Command.OrderNumber,
            requestShipOrder);

        var commandResult = await services.Mediator.Send(requestShipOrder);

        if (!commandResult)
        {
            return TypedResults.Problem(detail: "Ship order failed to process.", statusCode: 500);
        }

        return TypedResults.Ok();
    }

    public static async Task<Results<Ok<Order>, NotFound>> GetOrderAsync(int orderId, [AsParameters] OrderServices services)
    {
        // Only the Order owner may view an Order. A missing Order, another Buyer's Order and an
        // Order with no Buyer are deliberately indistinguishable: all are answered with 404.
        var callerIdentity = services.IdentityService.GetUserIdentity();
        if (string.IsNullOrEmpty(callerIdentity))
        {
            LogGetDenied(services.Logger,callerIdentity, orderId);
            return TypedResults.NotFound();
        }

        try
        {
            var order = await services.Queries.GetOrderAsync(orderId, callerIdentity);
            return TypedResults.Ok(order);
        }
        catch (KeyNotFoundException)
        {
            // The owner-scoped lookup found nothing: the denial worth signalling.
            LogGetDenied(services.Logger,callerIdentity, orderId);
            return TypedResults.NotFound();
        }
        catch
        {
            // Any other failure keeps its pre-existing 404, but is not a denial and is not logged as one.
            return TypedResults.NotFound();
        }
    }

    // Security signal: the owner-scoped lookup found no Order owned by the Caller, so the Caller
    // asked for an Order that is missing or is not theirs. Only the Caller's sub and the Order ID
    // are logged: never Order contents or the address.
    private static void LogCancelDenied(ILogger logger, string callerIdentity, int orderId)
    {
        logger.LogWarning(
            "Cancel denied: no Order {OrderId} owned by Caller {CallerSub}",
            orderId,
            callerIdentity);
    }

    private static void LogGetDenied(ILogger logger, string callerIdentity, int orderId)
    {
        logger.LogWarning(
            "Get denied: no Order {OrderId} owned by Caller {CallerSub}",
            orderId,
            callerIdentity);
    }

    public static async Task<Ok<IEnumerable<OrderSummary>>> GetOrdersByUserAsync([AsParameters] OrderServices services)
    {
        var userId = services.IdentityService.GetUserIdentity();
        var orders = await services.Queries.GetOrdersFromUserAsync(userId);
        return TypedResults.Ok(orders);
    }

    public static async Task<OrderDraftDTO> CreateOrderDraftAsync(CreateOrderDraftCommand command, [AsParameters] OrderServices services)
    {
        services.Logger.LogInformation(
            "Sending command: {CommandName} - {IdProperty}: {CommandId} ({@Command})",
            command.GetGenericTypeName(),
            nameof(command.BuyerId),
            command.BuyerId,
            command);

        return await services.Mediator.Send(command);
    }

    public static async Task<Results<Ok, BadRequest<string>>> CreateOrderAsync(
        [FromHeader(Name = "x-requestid")] Guid requestId,
        CreateOrderRequest request,
        [AsParameters] OrderServices services)
    {
        
        services.Logger.LogInformation(
            "Sending command: {CommandName} - {IdProperty}: {CommandId}",
            request.GetGenericTypeName(),
            nameof(request.UserId),
            request.UserId);

        if (requestId == Guid.Empty)
        {
            services.Logger.LogWarning(
                "Invalid IntegrationEvent - RequestId is missing - UserId: {UserId}",
                request.UserId);
            return TypedResults.BadRequest("RequestId is missing.");
        }

        using (services.Logger.BeginScope(new List<KeyValuePair<string, object>> { new("IdentifiedCommandId", requestId) }))
        {
            var createOrderCommand = new CreateOrderCommand(request.Items, request.UserId, request.UserName, request.City, request.Street,
                request.State, request.Country, request.ZipCode,
                request.PaymentToken);

            var requestCreateOrder = new IdentifiedCommand<CreateOrderCommand, bool>(createOrderCommand, requestId);

            services.Logger.LogInformation(
                "Sending command: {CommandName} - {IdProperty}: {CommandId} - RequestId: {RequestId}",
                requestCreateOrder.GetGenericTypeName(),
                nameof(requestCreateOrder.Command.UserId),
                requestCreateOrder.Command.UserId,
                requestCreateOrder.Id);

            var result = await services.Mediator.Send(requestCreateOrder);

            if (result)
            {
                services.Logger.LogInformation("CreateOrderCommand succeeded - RequestId: {RequestId}", requestId);
            }
            else
            {
                services.Logger.LogWarning("CreateOrderCommand failed - RequestId: {RequestId}", requestId);
            }

            return TypedResults.Ok();
        }
    }
}

public record CreateOrderRequest(
    string UserId,
    string UserName,
    string City,
    string Street,
    string State,
    string Country,
    string ZipCode,
    string PaymentToken,
    string Buyer,
    List<BasketItem> Items);
