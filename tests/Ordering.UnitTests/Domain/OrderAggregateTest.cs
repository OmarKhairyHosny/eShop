namespace eShop.Ordering.UnitTests.Domain;

using eShop.Ordering.Domain.AggregatesModel.OrderAggregate;
using eShop.Ordering.UnitTests.Domain;

[TestClass]
public class OrderAggregateTest
{
    public OrderAggregateTest()
    { }

    [TestMethod]
    public void Create_order_item_success()
    {
        //Arrange    
        var productId = 1;
        var productName = "FakeProductName";
        var unitPrice = 12;
        var discount = 15;
        var pictureUrl = "FakeUrl";
        var units = 5;

        //Act 
        var fakeOrderItem = new OrderItem(productId, productName, unitPrice, discount, pictureUrl, units);

        //Assert
        Assert.IsNotNull(fakeOrderItem);
    }

    [TestMethod]
    public void Invalid_number_of_units()
    {
        //Arrange    
        var productId = 1;
        var productName = "FakeProductName";
        var unitPrice = 12;
        var discount = 15;
        var pictureUrl = "FakeUrl";
        var units = -1;

        //Act - Assert
        Assert.ThrowsExactly<OrderingDomainException>(() => new OrderItem(productId, productName, unitPrice, discount, pictureUrl, units));
    }

    [TestMethod]
    public void Invalid_total_of_order_item_lower_than_discount_applied()
    {
        //Arrange    
        var productId = 1;
        var productName = "FakeProductName";
        var unitPrice = 12;
        var discount = 15;
        var pictureUrl = "FakeUrl";
        var units = 1;
        
        //Act - Assert
        Assert.ThrowsExactly<OrderingDomainException>(() => new OrderItem(productId, productName, unitPrice, discount, pictureUrl, units));       
    }

    [TestMethod]
    public void Invalid_discount_setting()
    {
        //Arrange    
        var productId = 1;
        var productName = "FakeProductName";
        var unitPrice = 12;
        var discount = 15;
        var pictureUrl = "FakeUrl";
        var units = 5;

        //Act 
        var fakeOrderItem = new OrderItem(productId, productName, unitPrice, discount, pictureUrl, units);

        //Assert
        Assert.ThrowsExactly<OrderingDomainException>(() => fakeOrderItem.SetNewDiscount(-1));
    }

    [TestMethod]
    public void Invalid_discount_setting_above_line_total()
    {
        //Arrange
        var productId = 1;
        var productName = "FakeProductName";
        var unitPrice = 10m;
        var discount = 0m;
        var pictureUrl = "FakeUrl";
        var units = 1;

        //Act
        var fakeOrderItem = new OrderItem(productId, productName, unitPrice, discount, pictureUrl, units);

        //Assert
        var exception = Assert.ThrowsExactly<OrderingDomainException>(() => fakeOrderItem.SetNewDiscount(50m));
        Assert.AreEqual("The total of order item is lower than applied discount", exception.Message);
        Assert.AreEqual(0m, fakeOrderItem.Discount);
    }

    [TestMethod]
    public void Invalid_negative_discount_on_create()
    {
        //Arrange
        var productId = 1;
        var productName = "FakeProductName";
        var unitPrice = 12;
        var discount = -5;
        var pictureUrl = "FakeUrl";
        var units = 1;

        //Act - Assert
        var exception = Assert.ThrowsExactly<OrderingDomainException>(() => new OrderItem(productId, productName, unitPrice, discount, pictureUrl, units));
        Assert.AreEqual("Discount is not valid", exception.Message);
    }

    [TestMethod]
    [DataRow(null)]
    [DataRow("")]
    [DataRow("   ")]
    public void Invalid_empty_product_name_on_create(string productName)
    {
        //Arrange
        var productId = 1;
        var unitPrice = 10m;
        var discount = 0m;
        var pictureUrl = "FakeUrl";
        var units = 1;

        //Act - Assert
        var exception = Assert.ThrowsExactly<OrderingDomainException>(() => new OrderItem(productId, productName, unitPrice, discount, pictureUrl, units));
        Assert.AreEqual("Product name is required", exception.Message);
    }

    [TestMethod]
    public void Invalid_negative_unit_price_on_create()
    {
        //Arrange
        var productId = 1;
        var productName = "cup";
        var unitPrice = -5m;
        var discount = 0m;
        var pictureUrl = "";
        var units = 1;

        //Act - Assert
        var exception = Assert.ThrowsExactly<OrderingDomainException>(() => new OrderItem(productId, productName, unitPrice, discount, pictureUrl, units));
        Assert.AreEqual("Unit price is not valid", exception.Message);
    }

    [TestMethod]
    public void Create_order_item_with_zero_unit_price_and_zero_discount_success()
    {
        //Arrange
        var productId = 1;
        var productName = "cup";
        var unitPrice = 0m;
        var discount = 0m;
        var pictureUrl = "";
        var units = 1;

        //Act
        var fakeOrderItem = new OrderItem(productId, productName, unitPrice, discount, pictureUrl, units);

        //Assert
        Assert.AreEqual(0m, fakeOrderItem.UnitPrice);
        Assert.AreEqual(0m, fakeOrderItem.Discount);
    }

    [TestMethod]
    public void Invalid_units_setting()
    {
        //Arrange    
        var productId = 1;
        var productName = "FakeProductName";
        var unitPrice = 12;
        var discount = 15;
        var pictureUrl = "FakeUrl";
        var units = 5;

        //Act 
        var fakeOrderItem = new OrderItem(productId, productName, unitPrice, discount, pictureUrl, units);

        //Assert
        Assert.ThrowsExactly<OrderingDomainException>(() => fakeOrderItem.AddUnits(-1));
    }

    [TestMethod]
    public void Invalid_zero_units_setting()
    {
        //Arrange    
        var productId = 1;
        var productName = "FakeProductName";
        var unitPrice = 12;
        var discount = 15;
        var pictureUrl = "FakeUrl";
        var units = 5;

        //Act 
        var fakeOrderItem = new OrderItem(productId, productName, unitPrice, discount, pictureUrl, units);

        //Assert
        var exception = Assert.ThrowsExactly<OrderingDomainException>(() => fakeOrderItem.AddUnits(0));
        Assert.AreEqual("Invalid units", exception.Message);
        Assert.AreEqual(units, fakeOrderItem.Units);
    }

    [TestMethod]
    public void when_add_two_times_on_the_same_item_then_the_total_of_order_should_be_the_sum_of_the_two_items()
    {
        var address = new AddressBuilder().Build();
        var order = new OrderBuilder(address)
            .AddOne(1, "cup", 10.0m, 0, string.Empty)
            .AddOne(1, "cup", 10.0m, 0, string.Empty)
            .Build();

        Assert.AreEqual(20.0m, order.GetTotal());
    }

    [TestMethod]
    public void add_same_item_with_higher_discount_checks_new_line_total()
    {
        var address = new AddressBuilder().Build();
        var order = new OrderBuilder(address)
            .AddOne(1, "cup", 10.0m, 0, string.Empty)
            .AddOne(1, "cup", 10.0m, 30.0m, string.Empty, 5)
            .Build();

        var orderItem = order.OrderItems.Single();
        Assert.AreEqual(6, orderItem.Units);
        Assert.AreEqual(30.0m, orderItem.Discount);
    }

    [TestMethod]
    public void Add_new_Order_raises_new_event()
    {
        //Arrange
        var street = "fakeStreet";
        var city = "FakeCity";
        var state = "fakeState";
        var country = "fakeCountry";
        var zipcode = "FakeZipCode";
        var paymentToken = "pm_test_123";
        var expectedResult = 1;

        //Act 
        var fakeOrder = new Order("1", "fakeName", new Address(street, city, state, country, zipcode), paymentToken);

        //Assert
        Assert.HasCount(expectedResult, fakeOrder.DomainEvents);
    }

    [TestMethod]
    public void Add_event_Order_explicitly_raises_new_event()
    {
        //Arrange   
        var street = "fakeStreet";
        var city = "FakeCity";
        var state = "fakeState";
        var country = "fakeCountry";
        var zipcode = "FakeZipCode";
        var paymentToken = "pm_test_123";
        var expectedResult = 2;

        //Act 
        var fakeOrder = new Order("1", "fakeName", new Address(street, city, state, country, zipcode), paymentToken);
        fakeOrder.AddDomainEvent(new OrderStartedDomainEvent(fakeOrder, "fakeName", "1", paymentToken));
        //Assert
        Assert.HasCount(expectedResult, fakeOrder.DomainEvents);
    }

    [TestMethod]
    public void Remove_event_Order_explicitly()
    {
        //Arrange    
        var street = "fakeStreet";
        var city = "FakeCity";
        var state = "fakeState";
        var country = "fakeCountry";
        var zipcode = "FakeZipCode";
        var paymentToken = "pm_test_123";
        var fakeOrder = new Order("1", "fakeName", new Address(street, city, state, country, zipcode), paymentToken);
        var @fakeEvent = new OrderStartedDomainEvent(fakeOrder, "1", "fakeName", paymentToken);
        var expectedResult = 1;

        //Act         
        fakeOrder.AddDomainEvent(@fakeEvent);
        fakeOrder.RemoveDomainEvent(@fakeEvent);
        //Assert
        Assert.HasCount(expectedResult, fakeOrder.DomainEvents);
    }
}
