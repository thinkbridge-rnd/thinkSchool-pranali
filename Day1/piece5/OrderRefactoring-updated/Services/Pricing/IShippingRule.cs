public interface IShippingRule
{
    bool TryCalculate(string? shippingMethod, decimal subtotal, string? discountCode, out decimal cost);
}
