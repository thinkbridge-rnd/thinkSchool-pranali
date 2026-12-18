using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

public class OrderServiceTests
{
    [Fact]
    public async Task CreateOrderAsync_RejectsQuantityAboveAvailableStock()
    {
        var product = new Product { Id = 1, Name = "Mouse", Price = 10m, Stock = 1 };
        var repository = new FakeOrderRepository(product);
        var service = new OrderService(repository, NullLogger<OrderService>.Instance);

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
        var service = new OrderService(repository, NullLogger<OrderService>.Instance);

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
        var service = new OrderService(repository, NullLogger<OrderService>.Instance);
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
        var freeShippingResult = await new OrderService(
                new FakeOrderRepository(new Product
                {
                    Id = 1,
                    Name = "Mouse",
                    Price = 10m,
                    Stock = 1
                }),
                NullLogger<OrderService>.Instance)
            .CreateOrderAsync(freeShippingRequest, CancellationToken.None);

        Assert.True(freeShippingResult.IsSuccess);
        Assert.NotNull(freeShippingResult.Response);
        Assert.Equal(0m, freeShippingResult.Response.Shipping);
        Assert.Equal(10.825m, freeShippingResult.Response.Total);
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
