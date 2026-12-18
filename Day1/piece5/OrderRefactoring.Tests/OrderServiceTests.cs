using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

public class OrderServiceTests
{
    [Fact]
    public async Task CreateOrderAsync_RejectsQuantityAboveAvailableStock()
    {
        var product = new Product { Id = 1, Name = "Mouse", Price = 10m, Stock = 1 };
        var repository = new FakeOrderRepository(product);
        var service = CreateService(repository);

        var result = await service.CreateOrderAsync(CreateRequest(2), CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Equal(OrderFailureKind.InsufficientStock, result.FailureKind);
        Assert.Null(repository.SavedOrder);
        Assert.Equal(1, product.Stock);
    }

    [Fact]
    public async Task CreateOrderAsync_AllowsPurchaseOfExactAvailableStock()
    {
        var product = new Product { Id = 1, Name = "Mouse", Price = 10m, Stock = 2 };
        var repository = new FakeOrderRepository(product);
        var service = CreateService(repository);

        var result = await service.CreateOrderAsync(CreateRequest(2), CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal(0, product.Stock);
        Assert.NotNull(repository.SavedOrder);
        Assert.Equal(2, repository.SavedOrder.Items.Single().Quantity);
    }

    [Fact]
    public async Task CreateOrderAsync_CalculatesTotalsAndHonorsDiscountShippingRules()
    {
        var product = new Product { Id = 1, Name = "Mouse", Price = 10m, Stock = 3 };
        var repository = new FakeOrderRepository(product);
        var service = CreateService(repository);
        var request = CreateRequest(1);
        request.Products[0].Quantity = 2;
        request.DiscountCode = "SAVE10";
        request.ShippingMethod = "express";

        var result = await service.CreateOrderAsync(request, CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Response);
        Assert.Equal(20m, result.Response.Subtotal);
        Assert.Equal(1.65m, result.Response.Tax);
        Assert.Equal(14.99m, result.Response.Shipping);
        Assert.Equal(2m, result.Response.Discount);
        Assert.Equal(34.64m, result.Response.Total);

        var freeShippingRequest = CreateRequest(1);
        freeShippingRequest.DiscountCode = "FREESHIP";
        freeShippingRequest.ShippingMethod = "express";
        var freeShippingResult = await CreateService(
                new FakeOrderRepository(new Product
                {
                    Id = 1,
                    Name = "Mouse",
                    Price = 10m,
                    Stock = 1
                }))
            .CreateOrderAsync(freeShippingRequest, CancellationToken.None);

        Assert.True(freeShippingResult.IsSuccess);
        Assert.NotNull(freeShippingResult.Response);
        Assert.Equal(0m, freeShippingResult.Response.Shipping);
        Assert.Equal(10.825m, freeShippingResult.Response.Total);

        var freeShippingOvernightRequest = CreateRequest(1);
        freeShippingOvernightRequest.DiscountCode = "FREESHIP";
        freeShippingOvernightRequest.ShippingMethod = "overnight";
        var freeShippingOvernightResult = await CreateService(
                new FakeOrderRepository(new Product
                {
                    Id = 1,
                    Name = "Mouse",
                    Price = 10m,
                    Stock = 1
                }))
            .CreateOrderAsync(freeShippingOvernightRequest, CancellationToken.None);

        Assert.True(freeShippingOvernightResult.IsSuccess);
        Assert.NotNull(freeShippingOvernightResult.Response);
        Assert.Equal(0m, freeShippingOvernightResult.Response.Shipping);

        var unknownShippingRequest = CreateRequest(1);
        unknownShippingRequest.ShippingMethod = "ground";
        var unknownShippingResult = await CreateService(
                new FakeOrderRepository(new Product
                {
                    Id = 1,
                    Name = "Mouse",
                    Price = 10m,
                    Stock = 1
                }))
            .CreateOrderAsync(unknownShippingRequest, CancellationToken.None);

        Assert.True(unknownShippingResult.IsSuccess);
        Assert.NotNull(unknownShippingResult.Response);
        Assert.Equal(5.99m, unknownShippingResult.Response.Shipping);
    }


    // Test: validation rejects orders with negative quantity
    [Fact]
    public async Task CreateOrderAsync_RejectsNegativeQuantity()
    {
        var repository = new FakeOrderRepository(
            new Product { Id = 1, Name = "Mouse", Price = 10m, Stock = 5 });
        var service = CreateService(repository);

        var result = await service.CreateOrderAsync(CreateRequest(-1), CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Equal("Quantity must be at least 1.", result.Error);
        Assert.Null(repository.SavedOrder);
    }

    // Test: SAVE20 gives no discount at a subtotal of 499
    [Fact]
    public async Task CreateOrderAsync_SaveTwenty_GivesNoDiscountJustBelow500()
    {
        var result = await PlaceOrderAsync(price: 4.99m, quantity: 100, discountCode: "SAVE20");

        Assert.True(result.IsSuccess);
        Assert.Equal(499.00m, result.Response!.Subtotal);
        Assert.Equal(0m, result.Response.Discount);
    }

    // Test: SAVE20 gives 20 percent at a subtotal of exactly 500
    [Fact]
    public async Task CreateOrderAsync_SaveTwenty_GivesTwentyPercentAtExactly500()
    {
        var result = await PlaceOrderAsync(price: 5m, quantity: 100, discountCode: "SAVE20");

        Assert.True(result.IsSuccess);
        Assert.Equal(500m, result.Response!.Subtotal);
        Assert.Equal(100m, result.Response.Discount);
    }

    // Test: shipping costs 5.99 at a subtotal of 199.99
    [Fact]
    public async Task CreateOrderAsync_ChargesShippingJustBelow200()
    {
        var result = await PlaceOrderAsync(price: 199.99m, quantity: 1);

        Assert.True(result.IsSuccess);
        Assert.Equal(199.99m, result.Response!.Subtotal);
        Assert.Equal(5.99m, result.Response.Shipping);
    }

    // Test: shipping is free at a subtotal of exactly 200
    [Fact]
    public async Task CreateOrderAsync_ShippingIsFreeAtExactly200()
    {
        var result = await PlaceOrderAsync(price: 200m, quantity: 1);

        Assert.True(result.IsSuccess);
        Assert.Equal(200m, result.Response!.Subtotal);
        Assert.Equal(0m, result.Response.Shipping);
    }

    private static Task<CreateOrderResult> PlaceOrderAsync(
        decimal price, int quantity, string? discountCode = null)
    {
        var repository = new FakeOrderRepository(
            new Product { Id = 1, Name = "Mouse", Price = price, Stock = quantity });
        var request = CreateRequest(quantity);
        request.DiscountCode = discountCode;

        return CreateService(repository).CreateOrderAsync(request, CancellationToken.None);
    }


    // Registers the pricing rules in the same order as Program.cs, so the test
    // checks the real DI resolution order.
    private static OrderService CreateService(IOrderRepository repository)
    {
        var services = new ServiceCollection();
        services.AddSingleton<IDiscountRule, SaveTenDiscountRule>();
        services.AddSingleton<IDiscountRule, SaveTwentyDiscountRule>();
        services.AddSingleton<IShippingRule, FreeShippingRule>();
        services.AddSingleton<IShippingRule, ExpressShippingRule>();
        services.AddSingleton<IShippingRule, OvernightShippingRule>();
        var provider = services.BuildServiceProvider();

        return new OrderService(
            repository,
            provider.GetServices<IDiscountRule>(),
            provider.GetServices<IShippingRule>(),
            NullLogger<OrderService>.Instance);
    }

    private static CreateOrderRequest CreateRequest(int quantity) =>
        new()
        {
            Customer = new CustomerDetails
            {
                Name = "Jane Smith",
                Email = "jane@example.com",
                Phone = "555-123-4567",
                Address = new ShippingAddress { PostalCode = "98101" }
            },
            Products = new List<OrderProductRequest>
            {
                new() { ProductId = 1, Quantity = quantity }
            }
        };

    private sealed class FakeOrderRepository : IOrderRepository
    {
        private readonly Product[] _products;

        public FakeOrderRepository(params Product[] products)
        {
            _products = products;
        }

        public Order? SavedOrder { get; private set; }

        public Task EnsureSampleProductsAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.CompletedTask;
        }

        public Task<IReadOnlyList<Product>> GetProductsByIdsAsync(
            IReadOnlyCollection<int> productIds,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            IReadOnlyList<Product> matchingProducts = _products
                .Where(product => productIds.Contains(product.Id))
                .ToArray();
            return Task.FromResult(matchingProducts);
        }

        public Task AddOrderAsync(Order order, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            SavedOrder = order;
            order.Id = 1;
            return Task.CompletedTask;
        }
    }
}
