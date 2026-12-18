public class OvernightShippingRule : IShippingRule
{
    private const decimal Cost = 24.99m;

    public bool TryCalculate(string? shippingMethod, decimal subtotal, string? discountCode, out decimal cost)
    {
        if (string.Equals(shippingMethod?.Trim(), "overnight", StringComparison.OrdinalIgnoreCase))
        {
            cost = Cost;
            return true;
        }

        cost = 0m;
        return false;
    }
}
