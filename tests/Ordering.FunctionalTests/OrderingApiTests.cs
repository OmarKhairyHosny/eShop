using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Asp.Versioning;
using Asp.Versioning.Http;
using eShop.Ordering.API.Application.Commands;
using eShop.Ordering.API.Application.Models;
using eShop.Ordering.API.Application.Queries;
using OrderStatus = eShop.Ordering.Domain.AggregatesModel.OrderAggregate.OrderStatus;
using eShop.Ordering.Infrastructure;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;

namespace eShop.Ordering.FunctionalTests;

public sealed class OrderingApiTests : IClassFixture<OrderingApiFixture>
{
    private readonly WebApplicationFactory<Program> _webApplicationFactory;
    private readonly HttpClient _httpClient;

    public OrderingApiTests(OrderingApiFixture fixture)
    {
        var handler = new ApiVersionHandler(new QueryStringApiVersionWriter(), new ApiVersion(1.0));

        _webApplicationFactory = fixture;
        _httpClient = _webApplicationFactory.CreateDefaultClient(handler);
    }

    [Fact]
    public async Task GetAllStoredOrdersWorks()
    {
        // Act
        var response = await _httpClient.GetAsync("api/orders", TestContext.Current.CancellationToken);
        var s = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        response.EnsureSuccessStatusCode();

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task CancelWithEmptyGuidFails()
    {
        // Act
        var content = new StringContent(BuildOrder(), UTF8Encoding.UTF8, "application/json")
        {
            Headers = { { "x-requestid", Guid.Empty.ToString() } }
        };
        var response = await _httpClient.PutAsync("/api/orders/cancel", content, TestContext.Current.CancellationToken);
        var s = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task CancelNonExistentOrderReturnsNotFound()
    {
        // Act
        var content = new StringContent(BuildOrder(), UTF8Encoding.UTF8, "application/json")
        {
            Headers = { { "x-requestid", Guid.NewGuid().ToString() } }
        };
        var response = await _httpClient.PutAsync("api/orders/cancel", content, TestContext.Current.CancellationToken);
        var s = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task OrderOwnerCancelsTheirSubmittedOrder()
    {
        var orderNumber = await PlaceOrderAsDefaultCallerAsync();

        var response = await _httpClient.SendAsync(CancelRequest(orderNumber, Guid.NewGuid()), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Cancelled", await GetOrderStatusAsDefaultCallerAsync(orderNumber));
    }

    [Fact]
    public async Task SecondCallerCannotCancelAnotherBuyersOrder()
    {
        var orderNumber = await PlaceOrderAsDefaultCallerAsync();
        var requestId = Guid.NewGuid();

        var denied = await _httpClient.SendAsync(CancelRequest(orderNumber, requestId).AsSecondCaller(), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, denied.StatusCode);
        Assert.Equal("Submitted", await GetOrderStatusAsDefaultCallerAsync(orderNumber));

        // A denied cancel must not be recorded as a handled request: replaying it is still denied.
        var replayed = await _httpClient.SendAsync(CancelRequest(orderNumber, requestId).AsSecondCaller(), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, replayed.StatusCode);
        Assert.Equal("Submitted", await GetOrderStatusAsDefaultCallerAsync(orderNumber));
    }

    [Fact]
    public async Task OrderOwnerCanReuseARequestIdThatWasDeniedToASecondCaller()
    {
        var orderNumber = await PlaceOrderAsDefaultCallerAsync();
        var requestId = Guid.NewGuid();

        var denied = await _httpClient.SendAsync(CancelRequest(orderNumber, requestId).AsSecondCaller(), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, denied.StatusCode);
        Assert.Equal("Submitted", await GetOrderStatusAsDefaultCallerAsync(orderNumber));

        // The denied cancel left no trace in the idempotency table, so the Order owner's cancel
        // with the same request ID is handled for real rather than answered as a duplicate.
        var byOrderOwner = await _httpClient.SendAsync(CancelRequest(orderNumber, requestId), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, byOrderOwner.StatusCode);
        Assert.Equal("Cancelled", await GetOrderStatusAsDefaultCallerAsync(orderNumber));
    }

    [Fact]
    public async Task DeniedCancelIsIndistinguishableFromCancellingAMissingOrder()
    {
        var orderNumber = await PlaceOrderAsDefaultCallerAsync();

        var denied = await _httpClient.SendAsync(CancelRequest(orderNumber, Guid.NewGuid()).AsSecondCaller(), TestContext.Current.CancellationToken);
        var missing = await _httpClient.SendAsync(CancelRequest(int.MaxValue, Guid.NewGuid()).AsSecondCaller(), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, denied.StatusCode);
        Assert.Equal(missing.StatusCode, denied.StatusCode);
        Assert.Equal(
            await missing.Content.ReadAsStringAsync(TestContext.Current.CancellationToken),
            await denied.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }

    private static HttpRequestMessage CancelRequest(int orderNumber, Guid requestId)
        => new(HttpMethod.Put, "api/orders/cancel")
        {
            Content = new StringContent(JsonSerializer.Serialize(new { OrderNumber = orderNumber }), UTF8Encoding.UTF8, "application/json")
            {
                Headers = { { "x-requestid", requestId.ToString() } }
            }
        };

    /// <summary>Places an Order whose owner is the default Caller and returns its number.</summary>
    private async Task<int> PlaceOrderAsDefaultCallerAsync()
    {
        var before = (await GetOrdersAsDefaultCallerAsync()).Select(o => o.OrderNumber).ToHashSet();

        var item = new BasketItem
        {
            Id = "1",
            ProductId = 12,
            ProductName = "Test",
            UnitPrice = 10,
            OldUnitPrice = 9,
            Quantity = 1,
            PictureUrl = null
        };
        var orderRequest = new CreateOrderRequest(AutoAuthorizeMiddleware.IDENTITY_ID, "TestUser", "City", "Street", "State", "Country", "12345", "pm_test_123", null, new List<BasketItem> { item });
        var content = new StringContent(JsonSerializer.Serialize(orderRequest), UTF8Encoding.UTF8, "application/json")
        {
            Headers = { { "x-requestid", Guid.NewGuid().ToString() } }
        };
        var response = await _httpClient.PostAsync("api/orders", content, TestContext.Current.CancellationToken);
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));

        var placed = Assert.Single(await GetOrdersAsDefaultCallerAsync(), o => !before.Contains(o.OrderNumber));
        Assert.Equal("Submitted", placed.Status);
        return placed.OrderNumber;
    }

    private async Task<List<OrderSummary>> GetOrdersAsDefaultCallerAsync()
        => await _httpClient.GetFromJsonAsync<List<OrderSummary>>("api/orders", TestContext.Current.CancellationToken);

    private async Task<string> GetOrderStatusAsDefaultCallerAsync(int orderNumber)
        => (await GetOrdersAsDefaultCallerAsync()).Single(o => o.OrderNumber == orderNumber).Status;

    [Fact]
    public async Task CancelWithEmptyGuidStillFailsBeforeTheOwnerLookup()
    {
        var response = await _httpClient.SendAsync(CancelRequest(int.MaxValue, Guid.Empty), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task ShipWithEmptyGuidFails()
    {
        // Act
        var request = new HttpRequestMessage(HttpMethod.Put, "api/orders/ship")
        {
            Content = new StringContent(BuildOrder(), UTF8Encoding.UTF8, "application/json")
            {
                Headers = { { "x-requestid", Guid.Empty.ToString() } }
            }
        }.AsAdministrator();
        var response = await _httpClient.SendAsync(request, TestContext.Current.CancellationToken);
        var s = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task ShipNonExistentOrderFails()
    {
        // Act
        var request = new HttpRequestMessage(HttpMethod.Put, "api/orders/ship")
        {
            Content = new StringContent(BuildOrder(), UTF8Encoding.UTF8, "application/json")
            {
                Headers = { { "x-requestid", Guid.NewGuid().ToString() } }
            }
        }.AsAdministrator();
        var response = await _httpClient.SendAsync(request, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
    }

    [Fact]
    public async Task OrderOwnerWithoutAdministratorRoleCannotShipTheirOwnOrder()
    {
        var orderNumber = await PlaceOrderAsDefaultCallerAsync();
        await MarkOrderPaidAsync(orderNumber);
        var requestId = Guid.NewGuid();

        var denied = await _httpClient.SendAsync(ShipRequest(orderNumber, requestId), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        Assert.Equal("Paid", await GetOrderStatusAsDefaultCallerAsync(orderNumber));

        // A denied ship must not be recorded as a handled request: replaying it is still denied.
        var replayed = await _httpClient.SendAsync(ShipRequest(orderNumber, requestId), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Forbidden, replayed.StatusCode);
        Assert.Equal("Paid", await GetOrderStatusAsDefaultCallerAsync(orderNumber));
    }

    [Fact]
    public async Task CallerWithAnotherRoleCannotShipAnOrder()
    {
        var orderNumber = await PlaceOrderAsDefaultCallerAsync();
        await MarkOrderPaidAsync(orderNumber);

        var denied = await _httpClient.SendAsync(ShipRequest(orderNumber, Guid.NewGuid()).WithRoles("support"), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        Assert.Equal("Paid", await GetOrderStatusAsDefaultCallerAsync(orderNumber));
    }

    [Fact]
    public async Task CallerWithoutAdministratorRoleIsForbiddenBeforeAnyOrderLookup()
    {
        // Neither a missing Order (500 for an Administrator) nor an invalid request ID (400)
        // is revealed to a Caller who may not ship at all.
        var missingOrder = await _httpClient.SendAsync(ShipRequest(int.MaxValue, Guid.NewGuid()), TestContext.Current.CancellationToken);
        var emptyRequestId = await _httpClient.SendAsync(ShipRequest(int.MaxValue, Guid.Empty), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Forbidden, missingOrder.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, emptyRequestId.StatusCode);
    }

    [Fact]
    public async Task UnauthenticatedCallerCannotShipAnOrder()
    {
        var orderNumber = await PlaceOrderAsDefaultCallerAsync();
        await MarkOrderPaidAsync(orderNumber);

        var denied = await _httpClient.SendAsync(ShipRequest(orderNumber, Guid.NewGuid()).AsUnauthenticatedCaller(), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Unauthorized, denied.StatusCode);
        Assert.Equal("Paid", await GetOrderStatusAsDefaultCallerAsync(orderNumber));
    }

    [Fact]
    public async Task AdministratorShipsAnotherBuyersPaidOrder()
    {
        var orderNumber = await PlaceOrderAsDefaultCallerAsync();
        await MarkOrderPaidAsync(orderNumber);

        var response = await _httpClient.SendAsync(
            ShipRequest(orderNumber, Guid.NewGuid()).AsSecondCaller().AsAdministrator(),
            TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Shipped", await GetOrderStatusAsDefaultCallerAsync(orderNumber));
    }

    private static HttpRequestMessage ShipRequest(int orderNumber, Guid requestId)
        => new(HttpMethod.Put, "api/orders/ship")
        {
            Content = new StringContent(JsonSerializer.Serialize(new { OrderNumber = orderNumber }), UTF8Encoding.UTF8, "application/json")
            {
                Headers = { { "x-requestid", requestId.ToString() } }
            }
        };

    /// <summary>
    /// Moves an Order straight to Paid, the only status it can be shipped from. Stock and payment
    /// confirmation arrive over the event bus, which the functional tests run without.
    /// </summary>
    private async Task MarkOrderPaidAsync(int orderNumber)
    {
        await using var scope = _webApplicationFactory.Services.CreateAsyncScope();
        var orderingContext = scope.ServiceProvider.GetRequiredService<OrderingContext>();

        var updated = await orderingContext.Orders
            .Where(o => o.Id == orderNumber)
            .ExecuteUpdateAsync(o => o.SetProperty(order => order.OrderStatus, OrderStatus.Paid), TestContext.Current.CancellationToken);

        Assert.Equal(1, updated);
        Assert.Equal("Paid", await GetOrderStatusAsDefaultCallerAsync(orderNumber));
    }

    [Fact]
    public async Task OrderOwnerViewsTheirOrder()
    {
        var orderNumber = await PlaceOrderAsDefaultCallerAsync();

        var response = await _httpClient.SendAsync(GetOrderRequest(orderNumber), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var order = await response.Content.ReadFromJsonAsync<Order>(TestContext.Current.CancellationToken);
        Assert.Equal(orderNumber, order.OrderNumber);
        Assert.Equal("Submitted", order.Status);
        Assert.Equal("Street", order.Street);
        Assert.Single(order.OrderItems);
    }

    [Fact]
    public async Task SecondCallerCannotViewAnotherBuyersOrder()
    {
        var orderNumber = await PlaceOrderAsDefaultCallerAsync();

        var denied = await _httpClient.SendAsync(GetOrderRequest(orderNumber).AsSecondCaller(), TestContext.Current.CancellationToken);
        var missing = await _httpClient.SendAsync(GetOrderRequest(int.MaxValue).AsSecondCaller(), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, denied.StatusCode);
        await AssertIdenticalResponsesAsync(missing, denied);
    }

    [Fact]
    public async Task SecondCallerWithAdministratorRoleCannotViewAnotherBuyersOrder()
    {
        var orderNumber = await PlaceOrderAsDefaultCallerAsync();

        var denied = await _httpClient.SendAsync(GetOrderRequest(orderNumber).AsSecondCaller().AsAdministrator(), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, denied.StatusCode);
    }

    [Fact]
    public async Task OrderWithNoBuyerCannotBeViewedByAnyone()
    {
        var orderNumber = await PlaceOrderAsDefaultCallerAsync();
        await RemoveBuyerFromOrderAsync(orderNumber);

        var formerOwner = await _httpClient.SendAsync(GetOrderRequest(orderNumber), TestContext.Current.CancellationToken);
        var secondCaller = await _httpClient.SendAsync(GetOrderRequest(orderNumber).AsSecondCaller(), TestContext.Current.CancellationToken);
        var missing = await _httpClient.SendAsync(GetOrderRequest(int.MaxValue), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, formerOwner.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, secondCaller.StatusCode);
        await AssertIdenticalResponsesAsync(missing, formerOwner);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public async Task OrderWithNoBuyerIsNotFoundForACallerWithNoIdentity(string callerIdentity)
    {
        // Asked straight of the query: a missing identity must never be compared with a missing Buyer.
        var orderNumber = await PlaceOrderAsDefaultCallerAsync();
        await RemoveBuyerFromOrderAsync(orderNumber);

        await using var scope = _webApplicationFactory.Services.CreateAsyncScope();
        var queries = scope.ServiceProvider.GetRequiredService<IOrderQueries>();

        await Assert.ThrowsAsync<KeyNotFoundException>(() => queries.GetOrderAsync(orderNumber, callerIdentity));
    }

    private static HttpRequestMessage GetOrderRequest(int orderNumber)
        => new(HttpMethod.Get, $"api/orders/{orderNumber}");

    private static async Task AssertIdenticalResponsesAsync(HttpResponseMessage expected, HttpResponseMessage actual)
    {
        Assert.Equal(expected.StatusCode, actual.StatusCode);
        Assert.Equal(expected.Content.Headers.ContentType, actual.Content.Headers.ContentType);
        Assert.Equal(
            await expected.Content.ReadAsStringAsync(TestContext.Current.CancellationToken),
            await actual.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }

    /// <summary>Leaves an Order with no Buyer, and so with no Order owner.</summary>
    private async Task RemoveBuyerFromOrderAsync(int orderNumber)
    {
        await using var scope = _webApplicationFactory.Services.CreateAsyncScope();
        var orderingContext = scope.ServiceProvider.GetRequiredService<OrderingContext>();

        var updated = await orderingContext.Orders
            .Where(o => o.Id == orderNumber)
            .ExecuteUpdateAsync(o => o.SetProperty(order => order.BuyerId, (int?)null), TestContext.Current.CancellationToken);

        Assert.Equal(1, updated);
    }

    [Fact]
    public async Task GetStoredOrdersWithOrderId()
    {
        // Act: an Order ID no test creates, so the result does not depend on test order
        var response = await _httpClient.GetAsync($"api/orders/{int.MaxValue}", TestContext.Current.CancellationToken);
        var responseStatus = response.StatusCode;

        // Assert
        Assert.Equal("NotFound", responseStatus.ToString());
    }

    [Fact]
    public async Task AddNewEmptyOrder()
    {
        // Act
        var content = new StringContent(JsonSerializer.Serialize(new Order()), UTF8Encoding.UTF8, "application/json")
        {
            Headers = { { "x-requestid", Guid.Empty.ToString() } }
        };
        var response = await _httpClient.PostAsync("api/orders", content, TestContext.Current.CancellationToken);
        var s = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task AddNewOrder()
    {
        // Act
        var item = new BasketItem
        {
            Id = "1",
            ProductId = 12,
            ProductName = "Test",
            UnitPrice = 10,
            OldUnitPrice = 9,
            Quantity = 1,
            PictureUrl = null
        };
        var OrderRequest = new CreateOrderRequest("1", "TestUser", null, null, null, null, null, "pm_test_123", null, new List<BasketItem> { item });
        var content = new StringContent(JsonSerializer.Serialize(OrderRequest), UTF8Encoding.UTF8, "application/json")
        {
            Headers = { { "x-requestid", Guid.NewGuid().ToString() } }
        };
        var response = await _httpClient.PostAsync("api/orders", content, TestContext.Current.CancellationToken);
        var s = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task PostDraftOrder()
    {
        // Act
        var item = new BasketItem
        {
            Id = "1",
            ProductId = 12,
            ProductName = "Test",
            UnitPrice = 10,
            OldUnitPrice = 9,
            Quantity = 1,
            PictureUrl = null
        };
        var bodyContent = new CustomerBasket("1", new List<BasketItem> { item });
        var content = new StringContent(JsonSerializer.Serialize(bodyContent), UTF8Encoding.UTF8, "application/json")
        {
            Headers = { { "x-requestid", Guid.NewGuid().ToString() } }
        };
        var response = await _httpClient.PostAsync("api/orders/draft", content, TestContext.Current.CancellationToken);
        var s = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task CreateOrderDraftSucceeds()
    {
        var payload = FakeOrderDraftCommand();
        var content = new StringContent(JsonSerializer.Serialize(FakeOrderDraftCommand()), UTF8Encoding.UTF8, "application/json")
        {
            Headers = { { "x-requestid", Guid.NewGuid().ToString() } }
        };
        var response = await _httpClient.PostAsync("api/orders/draft", content, TestContext.Current.CancellationToken);

        var s = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        var responseData = JsonSerializer.Deserialize<OrderDraftDTO>(s, new JsonSerializerOptions() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(payload.Items.Count(), responseData.OrderItems.Count());
        Assert.Equal(payload.Items.Sum(o => o.Quantity * o.UnitPrice), responseData.Total);
        AssertThatOrderItemsAreTheSameAsRequestPayloadItems(payload, responseData);
    }

    [Fact]
    public async Task RequestWithNothingSpecifiedRunsAsDefaultCallerWithNoRole()
    {
        var caller = await ProbeCallerAsync(NewCallerProbe());

        Assert.Equal(AutoAuthorizeMiddleware.IDENTITY_ID, caller.Sub);
        Assert.Equal(AutoAuthorizeMiddleware.IDENTITY_ID, caller.Name);
        Assert.False(caller.IsAdministrator);
    }

    [Fact]
    public async Task RequestCanRunAsSecondCaller()
    {
        var caller = await ProbeCallerAsync(NewCallerProbe().AsSecondCaller());

        Assert.Equal(TestCaller.SecondCallerId, caller.Sub);
        Assert.Equal(TestCaller.SecondCallerId, caller.Name);
        Assert.False(caller.IsAdministrator);
    }

    [Fact]
    public async Task RequestCanRunAsCallerWithAdministratorRole()
    {
        var caller = await ProbeCallerAsync(NewCallerProbe().AsAdministrator());

        Assert.Equal(AutoAuthorizeMiddleware.IDENTITY_ID, caller.Sub);
        Assert.True(caller.IsAdministrator);
    }

    [Fact]
    public async Task RequestCanRunAsSecondCallerWithAdministratorRole()
    {
        var caller = await ProbeCallerAsync(NewCallerProbe().AsSecondCaller().AsAdministrator());

        Assert.Equal(TestCaller.SecondCallerId, caller.Sub);
        Assert.True(caller.IsAdministrator);
    }

    [Fact]
    public async Task CallerChosenForOneRequestDoesNotLeakIntoTheNext()
    {
        await ProbeCallerAsync(NewCallerProbe().AsSecondCaller().AsAdministrator());

        var caller = await ProbeCallerAsync(NewCallerProbe());

        Assert.Equal(AutoAuthorizeMiddleware.IDENTITY_ID, caller.Sub);
        Assert.False(caller.IsAdministrator);
    }

    private static HttpRequestMessage NewCallerProbe() => new(HttpMethod.Get, OrderingApiFixture.CallerProbePath);

    private async Task<CallerProbeResult> ProbeCallerAsync(HttpRequestMessage request)
    {
        var response = await _httpClient.SendAsync(request, TestContext.Current.CancellationToken);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<CallerProbeResult>(TestContext.Current.CancellationToken);
    }

    private CreateOrderDraftCommand FakeOrderDraftCommand()
    {
        return new CreateOrderDraftCommand(
            BuyerId: Guid.NewGuid().ToString(),
            new List<BasketItem>()
            {
                new BasketItem()
                {
                    Id = Guid.NewGuid().ToString(),
                    ProductId = 1,
                    ProductName = "Test Product 1",
                    UnitPrice = 10.2m,
                    OldUnitPrice = 9.8m,
                    Quantity = 2,
                    PictureUrl = Guid.NewGuid().ToString(),
                }
            });
    }

    private static void AssertThatOrderItemsAreTheSameAsRequestPayloadItems(CreateOrderDraftCommand payload, OrderDraftDTO responseData)
    {
        // check that OrderItems contain all product Ids from the payload
        var payloadItemsProductIds = payload.Items.Select(x => x.ProductId);
        var orderItemsProductIds = responseData.OrderItems.Select(x => x.ProductId);
        Assert.All(orderItemsProductIds, orderItemProdId => payloadItemsProductIds.Contains(orderItemProdId));
        // TODO: might need to add more asserts in here
    }

    string BuildOrder()
    {
        var order = new
        {
            OrderNumber = "-1"
        };
        return JsonSerializer.Serialize(order);
    }
}
