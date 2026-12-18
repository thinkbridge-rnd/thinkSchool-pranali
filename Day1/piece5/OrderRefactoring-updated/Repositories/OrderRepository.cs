using Microsoft.EntityFrameworkCore;

public class OrderRepository : IOrderRepository
{
    private readonly AppDbContext _dbContext;

    public OrderRepository(AppDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task EnsureSampleProductsAsync(CancellationToken cancellationToken)
    {
        if (await _dbContext.Products.AnyAsync(cancellationToken))
        {
            return;
        }

        await _dbContext.Products.AddRangeAsync(
            new[]
            {
                new Product { Id = 1, Name = "Laptop", Sku = "LAP-100", Price = 999.99m, Stock = 25 },
                new Product { Id = 2, Name = "Mouse", Sku = "MOU-200", Price = 29.50m, Stock = 100 },
                new Product { Id = 3, Name = "Keyboard", Sku = "KEY-300", Price = 79.99m, Stock = 50 },
                new Product { Id = 4, Name = "Monitor", Sku = "MON-400", Price = 349.00m, Stock = 20 }
            },
            cancellationToken);

        await _dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<Product>> GetProductsByIdsAsync(
        IReadOnlyCollection<int> productIds,
        CancellationToken cancellationToken)
    {
        return await _dbContext.Products
            .Where(product => productIds.Contains(product.Id))
            .ToListAsync(cancellationToken);
    }

    public async Task AddOrderAsync(
        Order order,
        CancellationToken cancellationToken)
    {
        await _dbContext.Orders.AddAsync(order, cancellationToken);
        await _dbContext.SaveChangesAsync(cancellationToken);
    }
}