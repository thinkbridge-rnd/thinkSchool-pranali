public class ExpressShippingRule : IShippingRule
{
    private const decimal Cost = 14.99m;

    public bool TryCalculate(string? shippingMethod, decimal subtotal, string? discountCode, out decimal cost)
    {
        if (string.Equals(shippingMethod?.Trim(), "express", StringComparison.OrdinalIgnoreCase))
        {
            cost = Cost;
            return true;
        }

        cost = 0m;
        return false;
    }
}
