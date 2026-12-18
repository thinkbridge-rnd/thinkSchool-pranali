public class FreeShippingRule : IShippingRule
{
    private const decimal MinimumSubtotal = 200m;

    public bool TryCalculate(string? shippingMethod, decimal subtotal, string? discountCode, out decimal cost)
    {
        if (subtotal >= MinimumSubtotal ||
            string.Equals(discountCode?.Trim(), "FREESHIP", StringComparison.OrdinalIgnoreCase))
        {
            cost = 0m;
            return true;
        }

        cost = 0m;
        return false;
    }
}
