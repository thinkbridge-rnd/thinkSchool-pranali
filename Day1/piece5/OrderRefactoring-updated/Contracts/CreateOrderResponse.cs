public sealed record CreateOrderResponse(
    int OrderId,
    string CustomerName,
    string CustomerEmail,
    decimal Subtotal,
    decimal Tax,
    decimal Shipping,
    decimal Discount,
    decimal Total,
    string Status,
    DateTime CreatedAt,
    IReadOnlyList<OrderItemResponse> Items);

public sealed record OrderItemResponse(
    int Id,
    int OrderId,
    int ProductId,
    string ProductName,
    decimal UnitPrice,
    int Quantity,
    decimal LineTotal,
    decimal TaxAmount);

public sealed record CreateOrderResult(
    CreateOrderResponse? Response,
    string? Error,
    OrderFailureKind? FailureKind)
{
    public bool IsSuccess => Response is not null;

    public static CreateOrderResult Success(CreateOrderResponse response) =>
        new(response, null, null);

    public static CreateOrderResult Failure(
        string error,
        OrderFailureKind failureKind = OrderFailureKind.Validation) =>
        new(null, error, failureKind);
}

public enum OrderFailureKind
{
    Validation,
    ProductNotFound,
    InsufficientStock,
    ConcurrencyConflict
}
