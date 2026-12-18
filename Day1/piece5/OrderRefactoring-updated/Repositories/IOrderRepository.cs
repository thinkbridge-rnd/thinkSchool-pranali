public interface IOrderRepository
{
    Task EnsureSampleProductsAsync(CancellationToken cancellationToken);

    Task<IReadOnlyList<Product>> GetProductsByIdsAsync(
        IReadOnlyCollection<int> productIds,
        CancellationToken cancellationToken);

    Task AddOrderAsync(
        Order order,
        CancellationToken cancellationToken);
}