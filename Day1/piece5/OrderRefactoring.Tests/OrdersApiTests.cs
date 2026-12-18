using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;

public class OrdersApiTests
{
    [Fact]
    public async Task PostOrders_AllowsOrderingEntireStockAndPersistsOrder()
    {
        using var factory = new OrdersApiFactory();
        using var client = factory.CreateClient();
        await AssertOptimisticStockConflictIsDetected(factory);

        var request = new CreateOrderRequest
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
                new() { ProductId = 2, Quantity = 100 }
            }
        };

        var response = await client.PostAsJsonAsync("/api/orders", request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var orderResponse = await response.Content.ReadFromJsonAsync<CreateOrderResponse>();
        Assert.NotNull(orderResponse);
        Assert.True(orderResponse.OrderId > 0);
        Assert.Single(orderResponse.Items);
        Assert.Equal(100, orderResponse.Items[0].Quantity);

        var overStockResponse = await client.PostAsJsonAsync("/api/orders", request);
        Assert.Equal(HttpStatusCode.Conflict, overStockResponse.StatusCode);

        await using var scope = factory.Services.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var product = await dbContext.Products.SingleAsync(item => item.Id == 2);
        var savedOrder = await dbContext.Orders
            .Include(order => order.Items)
            .SingleAsync(order => order.Id == orderResponse.OrderId);

        Assert.Equal(0, product.Stock);
        Assert.Single(savedOrder.Items);
        Assert.Equal(100, savedOrder.Items[0].Quantity);
        Assert.Equal(savedOrder.Id, savedOrder.Items[0].OrderId);
        Assert.Equal(savedOrder.Items[0].Id, orderResponse.Items[0].Id);
        Assert.Equal(savedOrder.Id, orderResponse.Items[0].OrderId);
        Assert.Equal(1, await dbContext.Orders.CountAsync());
    }

    private static async Task AssertOptimisticStockConflictIsDetected(
        WebApplicationFactory<Program> factory)
    {
        await using var firstScope = factory.Services.CreateAsyncScope();
        await using var secondScope = factory.Services.CreateAsyncScope();
        var firstContext = firstScope.ServiceProvider.GetRequiredService<AppDbContext>();
        var secondContext = secondScope.ServiceProvider.GetRequiredService<AppDbContext>();
        var firstProduct = await firstContext.Products.SingleAsync(item => item.Id == 1);
        var staleProduct = await secondContext.Products.SingleAsync(item => item.Id == 1);

        firstProduct.Stock--;
        await firstContext.SaveChangesAsync();

        staleProduct.Stock -= 2;
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(
            () => secondContext.SaveChangesAsync());
    }

    private sealed class OrdersApiFactory : WebApplicationFactory<Program>
    {
        private readonly string _databaseName = $"orders-tests-{Guid.NewGuid():N}";

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<AppDbContext>();
                services.RemoveAll<DbContextOptions<AppDbContext>>();
                services.AddDbContext<AppDbContext>(options =>
                    options.UseInMemoryDatabase(_databaseName));
            });
        }
    }
}
