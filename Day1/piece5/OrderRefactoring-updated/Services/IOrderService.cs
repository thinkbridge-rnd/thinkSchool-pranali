public interface IOrderService
{
    Task<CreateOrderResult> CreateOrderAsync(
        CreateOrderRequest? request,
        CancellationToken cancellationToken);
}
