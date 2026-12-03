using eShop.Ordering.Domain.AggregatesModel.OrderAggregate;

namespace eShop.Ordering.UnitTests.Domain;

[TestClass]
public class AddressTest
{
    private static Address CreateAddress(string city = "Redmond") =>
        new("123 Main St", city, "WA", "USA", "98052");

    [TestMethod]
    public void Addresses_with_same_fields_are_equal()
    {
        var a = CreateAddress();
        var b = CreateAddress();

        Assert.AreEqual(a, b);
        Assert.AreEqual(a.GetHashCode(), b.GetHashCode());
    }

    [TestMethod]
    public void Addresses_with_different_city_are_not_equal()
    {
        var a = CreateAddress("Redmond");
        var b = CreateAddress("Seattle");

        Assert.AreNotEqual(a, b);
    }
}
