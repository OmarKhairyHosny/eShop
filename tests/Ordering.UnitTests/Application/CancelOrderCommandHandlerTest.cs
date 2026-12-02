using eShop.Ordering.API.Application.IntegrationEvents.EventHandling;
using eShop.Ordering.API.Application.IntegrationEvents.Events;
using eShop.Ordering.Domain.AggregatesModel.OrderAggregate;

namespace eShop.Ordering.UnitTests.Application;

[TestClass]
public class CancelOrderCommandHandlerTest
{
    private const int OrderNumber = 7;
    private const int OrderOwnerBuyerId = 42;
    private const string OrderOwnerSub = "order-owner-sub";
    private const string SecondCallerSub = "second-caller-sub";

    private readonly IOrderRepository _orderRepositoryMock = Substitute.For<IOrderRepository>();
    private readonly IBuyerRepository _buyerRepositoryMock = Substitute.For<IBuyerRepository>();
    private readonly IIdentityService _identityServiceMock = Substitute.For<IIdentityService>();
    private readonly RecordingLogger<CancelOrderCommandHandler> _logger = new();

    public CancelOrderCommandHandlerTest()
    {
        _buyerRepositoryMock.FindByIdAsync(OrderOwnerBuyerId)
            .Returns(Task.FromResult(new Buyer(OrderOwnerSub, "Order owner")));
        _orderRepositoryMock.UnitOfWork.SaveEntitiesAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(true));
    }

    [TestMethod]
    public async Task Order_owner_cancels_their_order()
    {
        var order = GivenOrder(buyerId: OrderOwnerBuyerId);
        _identityServiceMock.GetUserIdentity().Returns(OrderOwnerSub);

        var result = await NewHandler().Handle(new CancelOrderCommand(OrderNumber), CancellationToken.None);

        Assert.IsTrue(result);
        Assert.AreEqual(OrderStatus.Cancelled, order.OrderStatus);
        await _orderRepositoryMock.UnitOfWork.Received(1).SaveEntitiesAsync(Arg.Any<CancellationToken>());
        Assert.IsEmpty(_logger.Warnings.ToList());
    }

    [TestMethod]
    public async Task Caller_who_is_not_the_order_owner_is_refused_and_nothing_is_saved()
    {
        var order = GivenOrder(buyerId: OrderOwnerBuyerId);
        _identityServiceMock.GetUserIdentity().Returns(SecondCallerSub);

        var result = await NewHandler().Handle(new CancelOrderCommand(OrderNumber), CancellationToken.None);

        await AssertRefusedWithoutSaving(result, order);
        AssertSingleDenialWarning(SecondCallerSub);
    }

    [TestMethod]
    public async Task Order_with_no_buyer_has_no_owner_and_is_refused_and_nothing_is_saved()
    {
        var order = GivenOrder(buyerId: null);
        _identityServiceMock.GetUserIdentity().Returns(OrderOwnerSub);

        var result = await NewHandler().Handle(new CancelOrderCommand(OrderNumber), CancellationToken.None);

        await AssertRefusedWithoutSaving(result, order);
        AssertSingleDenialWarning(OrderOwnerSub);
    }

    [TestMethod]
    public async Task Missing_caller_identity_is_refused_and_nothing_is_saved()
    {
        var order = GivenOrder(buyerId: OrderOwnerBuyerId);
        _identityServiceMock.GetUserIdentity().Returns((string)null);

        var result = await NewHandler().Handle(new CancelOrderCommand(OrderNumber), CancellationToken.None);

        await AssertRefusedWithoutSaving(result, order);
        AssertSingleDenialWarning(callerSub: null);
    }

    [TestMethod]
    public async Task Missing_caller_identity_is_refused_even_when_the_buyer_record_is_missing()
    {
        // A null identity must never compare equal to a Buyer that could not be loaded.
        var order = GivenOrder(buyerId: 999);
        _identityServiceMock.GetUserIdentity().Returns((string)null);

        var result = await NewHandler().Handle(new CancelOrderCommand(OrderNumber), CancellationToken.None);

        await AssertRefusedWithoutSaving(result, order);
    }

    [TestMethod]
    public async Task Caller_is_refused_and_nothing_is_saved_when_the_orders_buyer_record_is_missing()
    {
        // The Order points at a Buyer that cannot be loaded, so it has no provable Order owner.
        const int missingBuyerId = 999;
        var order = GivenOrder(buyerId: missingBuyerId);
        _buyerRepositoryMock.FindByIdAsync(missingBuyerId).Returns(Task.FromResult<Buyer>(null));
        _identityServiceMock.GetUserIdentity().Returns(OrderOwnerSub);

        var result = await NewHandler().Handle(new CancelOrderCommand(OrderNumber), CancellationToken.None);

        await AssertRefusedWithoutSaving(result, order);
        AssertSingleDenialWarning(OrderOwnerSub);
    }

    [TestMethod]
    public async Task Failed_payment_cancels_the_order_without_a_caller()
    {
        var order = GivenOrder(buyerId: OrderOwnerBuyerId);
        var handler = new CancelOrderForFailedPaymentCommandHandler(_orderRepositoryMock);

        var result = await handler.Handle(new CancelOrderForFailedPaymentCommand(OrderNumber), CancellationToken.None);

        Assert.IsTrue(result);
        Assert.AreEqual(OrderStatus.Cancelled, order.OrderStatus);
    }

    [TestMethod]
    public async Task Payment_failed_event_does_not_go_through_the_caller_guarded_cancel()
    {
        var mediator = Substitute.For<IMediator>();
        var handler = new OrderPaymentFailedIntegrationEventHandler(
            mediator, Substitute.For<ILogger<OrderPaymentFailedIntegrationEventHandler>>());

        await handler.Handle(new OrderPaymentFailedIntegrationEvent(OrderNumber));

        await mediator.Received(1).Send(new CancelOrderForFailedPaymentCommand(OrderNumber), Arg.Any<CancellationToken>());
        await mediator.DidNotReceive().Send(Arg.Any<CancelOrderCommand>(), Arg.Any<CancellationToken>());
    }

    private CancelOrderCommandHandler NewHandler()
        => new(_orderRepositoryMock, _buyerRepositoryMock, _identityServiceMock, _logger);

    /// <summary>
    /// Exactly one warning, carrying the Caller's sub and the Order ID and nothing else
    /// (no Order contents, no address).
    /// </summary>
    private void AssertSingleDenialWarning(string callerSub)
    {
        var warnings = _logger.Warnings.ToList();
        Assert.HasCount(1, warnings);
        var warning = warnings[0];

        Assert.AreEqual(callerSub, warning.Values["CallerSub"]);
        Assert.AreEqual(OrderNumber, warning.Values["OrderId"]);
        Assert.HasCount(2, warning.Values);
        Assert.Contains(OrderNumber.ToString(), warning.Message);
        if (callerSub is not null)
        {
            Assert.Contains(callerSub, warning.Message);
        }
    }

    private Order GivenOrder(int? buyerId)
    {
        var order = new Order("userId", "fakeName", new Address("street", "city", "state", "country", "zipcode"), "pm_test_123", buyerId);
        _orderRepositoryMock.GetAsync(OrderNumber).Returns(Task.FromResult(order));
        return order;
    }

    private async Task AssertRefusedWithoutSaving(bool result, Order order)
    {
        Assert.IsFalse(result);
        Assert.AreEqual(OrderStatus.Submitted, order.OrderStatus);
        await _orderRepositoryMock.UnitOfWork.DidNotReceive().SaveEntitiesAsync(Arg.Any<CancellationToken>());
    }
}
