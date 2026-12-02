namespace eShop.Ordering.UnitTests.Application;

using Microsoft.AspNetCore.Http.HttpResults;
using eShop.Ordering.API.Application.Queries;
using Order = eShop.Ordering.API.Application.Queries.Order;
using NSubstitute.ExceptionExtensions;

[TestClass]
public class OrdersWebApiTest
{
    private readonly IMediator _mediatorMock;
    private readonly IOrderQueries _orderQueriesMock;
    private readonly IIdentityService _identityServiceMock;
    private readonly ILogger<OrderServices> _loggerMock;

    public OrdersWebApiTest()
    {
        _mediatorMock = Substitute.For<IMediator>();
        _orderQueriesMock = Substitute.For<IOrderQueries>();
        _identityServiceMock = Substitute.For<IIdentityService>();
        _loggerMock = Substitute.For<ILogger<OrderServices>>();
    }

    [TestMethod]
    public async Task Cancel_order_with_requestId_success()
    {
        // Arrange
        GivenCallerIsOrderOwner(orderNumber: 1);
        _mediatorMock.Send(Arg.Any<IdentifiedCommand<CancelOrderCommand, bool>>(), default)
            .Returns(Task.FromResult(true));

        // Act
        var orderServices = new OrderServices(_mediatorMock, _orderQueriesMock, _identityServiceMock, _loggerMock);
        var result = await OrdersApi.CancelOrderAsync(Guid.NewGuid(), new CancelOrderCommand(1), orderServices);

        // Assert
        Assert.IsInstanceOfType<Ok>(result.Result);
    }

    [TestMethod]
    public async Task Cancel_order_bad_request()
    {
        // Arrange
        _mediatorMock.Send(Arg.Any<IdentifiedCommand<CancelOrderCommand, bool>>(), default)
            .Returns(Task.FromResult(true));

        // Act
        var orderServices = new OrderServices(_mediatorMock, _orderQueriesMock, _identityServiceMock, _loggerMock);
        var result = await OrdersApi.CancelOrderAsync(Guid.Empty, new CancelOrderCommand(1), orderServices);

        // Assert
        Assert.IsInstanceOfType<BadRequest<string>>(result.Result);
    }

    [TestMethod]
    public async Task Ship_order_with_requestId_success()
    {
        // Arrange
        _mediatorMock.Send(Arg.Any<IdentifiedCommand<ShipOrderCommand, bool>>(), default)
            .Returns(Task.FromResult(true));

        // Act
        var orderServices = new OrderServices(_mediatorMock, _orderQueriesMock, _identityServiceMock, _loggerMock);
        var result = await OrdersApi.ShipOrderAsync(Guid.NewGuid(), new ShipOrderCommand(1), orderServices);

        // Assert
        Assert.IsInstanceOfType<Ok>(result.Result);

    }

    [TestMethod]
    public async Task Ship_order_bad_request()
    {
        // Arrange
        _mediatorMock.Send(Arg.Any<IdentifiedCommand<CreateOrderCommand, bool>>(), default)
            .Returns(Task.FromResult(true));

        // Act
        var orderServices = new OrderServices(_mediatorMock, _orderQueriesMock, _identityServiceMock, _loggerMock);
        var result = await OrdersApi.ShipOrderAsync(Guid.Empty, new ShipOrderCommand(1), orderServices);

        // Assert
        Assert.IsInstanceOfType<BadRequest<string>>(result.Result);
    }

    [TestMethod]
    public async Task Get_orders_success()
    {
        // Arrange
        var fakeDynamicResult = Enumerable.Empty<OrderSummary>();

        _identityServiceMock.GetUserIdentity()
            .Returns(Guid.NewGuid().ToString());

        _orderQueriesMock.GetOrdersFromUserAsync(Guid.NewGuid().ToString())
            .Returns(Task.FromResult(fakeDynamicResult));

        // Act
        var orderServices = new OrderServices(_mediatorMock, _orderQueriesMock, _identityServiceMock, _loggerMock);
        var result = await OrdersApi.GetOrdersByUserAsync(orderServices);

        // Assert
        Assert.IsInstanceOfType<Ok<IEnumerable<OrderSummary>>>(result);
    }

    [TestMethod]
    public async Task Get_order_success()
    {
        // Arrange
        var fakeOrderId = 123;
        var fakeDynamicResult = new Order();
        _identityServiceMock.GetUserIdentity().Returns(CallerSub);
        _orderQueriesMock.GetOrderAsync(fakeOrderId, CallerSub)
            .Returns(Task.FromResult(fakeDynamicResult));

        // Act
        var orderServices = new OrderServices(_mediatorMock, _orderQueriesMock, _identityServiceMock, _loggerMock);
        var result = await OrdersApi.GetOrderAsync(fakeOrderId, orderServices);

        // Assert
        Assert.IsInstanceOfType<Ok<Order>>(result.Result);
        Assert.AreSame(fakeDynamicResult, ((Ok<Order>)result.Result).Value);
    }

    [TestMethod]
    public async Task Get_order_fails()
    {
        // Arrange
        var fakeOrderId = 123;
        _identityServiceMock.GetUserIdentity().Returns(CallerSub);
#pragma warning disable NS5003
        _orderQueriesMock.GetOrderAsync(Arg.Any<int>(), Arg.Any<string>())
            .Throws(new KeyNotFoundException());
#pragma warning restore NS5003

        // Act
        var orderServices = new OrderServices(_mediatorMock, _orderQueriesMock, _identityServiceMock, _loggerMock);
        var result = await OrdersApi.GetOrderAsync(fakeOrderId, orderServices);

        // Assert
        Assert.IsInstanceOfType<NotFound>(result.Result);
    }

    [TestMethod]
    public async Task Get_order_passes_the_callers_identity_and_the_requested_order_to_the_query()
    {
        _identityServiceMock.GetUserIdentity().Returns(CallerSub);
        var services = new OrderServices(_mediatorMock, _orderQueriesMock, _identityServiceMock, _loggerMock);

        await OrdersApi.GetOrderAsync(123, services);

        await _orderQueriesMock.Received(1).GetOrderAsync(123, CallerSub);
        Assert.HasCount(1, _orderQueriesMock.ReceivedCalls());
    }

    [TestMethod]
    public async Task Get_order_returns_not_found_when_the_query_finds_no_order_owned_by_the_caller()
    {
        _identityServiceMock.GetUserIdentity().Returns(CallerSub);
#pragma warning disable NS5003
        _orderQueriesMock.GetOrderAsync(123, CallerSub)
            .Throws(new KeyNotFoundException());
#pragma warning restore NS5003
        var services = new OrderServices(_mediatorMock, _orderQueriesMock, _identityServiceMock, _loggerMock);

        var result = await OrdersApi.GetOrderAsync(123, services);

        Assert.IsInstanceOfType<NotFound>(result.Result);
    }

    [TestMethod]
    [DataRow(null)]
    [DataRow("")]
    public async Task Get_order_returns_not_found_and_runs_no_query_when_caller_has_no_identity(string callerIdentity)
    {
        _identityServiceMock.GetUserIdentity().Returns(callerIdentity);
        _orderQueriesMock.GetOrderAsync(Arg.Any<int>(), Arg.Any<string>())
            .Returns(Task.FromResult(new Order()));
        var services = new OrderServices(_mediatorMock, _orderQueriesMock, _identityServiceMock, _loggerMock);

        var result = await OrdersApi.GetOrderAsync(123, services);

        Assert.IsInstanceOfType<NotFound>(result.Result);
        Assert.IsEmpty(_orderQueriesMock.ReceivedCalls());
    }

    [TestMethod]
    public async Task Cancel_order_returns_problem_when_command_fails()
    {
        GivenCallerIsOrderOwner(orderNumber: 1);
        _mediatorMock.Send(Arg.Any<IdentifiedCommand<CancelOrderCommand, bool>>(), default)
            .Returns(Task.FromResult(false));
        var services = new OrderServices(_mediatorMock, _orderQueriesMock, _identityServiceMock, _loggerMock);

        var result = await OrdersApi.CancelOrderAsync(Guid.NewGuid(), new CancelOrderCommand(1), services);

        var problem = Assert.IsInstanceOfType<ProblemHttpResult>(result.Result);
        Assert.AreEqual(500, problem.StatusCode);
    }

    [TestMethod]
    public async Task Ship_order_returns_problem_when_command_fails()
    {
        _mediatorMock.Send(Arg.Any<IdentifiedCommand<ShipOrderCommand, bool>>(), default)
            .Returns(Task.FromResult(false));
        var services = new OrderServices(_mediatorMock, _orderQueriesMock, _identityServiceMock, _loggerMock);

        var result = await OrdersApi.ShipOrderAsync(Guid.NewGuid(), new ShipOrderCommand(1), services);

        var problem = Assert.IsInstanceOfType<ProblemHttpResult>(result.Result);
        Assert.AreEqual(500, problem.StatusCode);
    }

    [TestMethod]
    public async Task Cancel_order_returns_not_found_and_sends_no_command_when_caller_is_not_the_order_owner()
    {
        _identityServiceMock.GetUserIdentity().Returns(CallerSub);
        _orderQueriesMock.IsOrderOwnerAsync(1, CallerSub).Returns(Task.FromResult(false));
        var services = new OrderServices(_mediatorMock, _orderQueriesMock, _identityServiceMock, _loggerMock);

        var result = await OrdersApi.CancelOrderAsync(Guid.NewGuid(), new CancelOrderCommand(1), services);

        Assert.IsInstanceOfType<NotFound>(result.Result);
        Assert.IsEmpty(_mediatorMock.ReceivedCalls());
    }

    [TestMethod]
    public async Task Cancel_order_owner_lookup_is_scoped_to_the_requested_order()
    {
        GivenCallerIsOrderOwner(orderNumber: 1);
        var services = new OrderServices(_mediatorMock, _orderQueriesMock, _identityServiceMock, _loggerMock);

        // The Caller owns Order 1, not Order 2.
        var result = await OrdersApi.CancelOrderAsync(Guid.NewGuid(), new CancelOrderCommand(2), services);

        Assert.IsInstanceOfType<NotFound>(result.Result);
        Assert.IsEmpty(_mediatorMock.ReceivedCalls());
    }

    private const string CallerSub = "caller-sub";

    private void GivenCallerIsOrderOwner(int orderNumber)
    {
        _identityServiceMock.GetUserIdentity().Returns(CallerSub);
        _orderQueriesMock.IsOrderOwnerAsync(orderNumber, CallerSub).Returns(Task.FromResult(true));
    }
}
