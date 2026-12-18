public class SaveTwentyDiscountRule : IDiscountRule
{
    private const decimal DiscountRate = 0.20m;
    private const decimal MinimumSubtotal = 500m;

    public bool TryCalculate(string? discountCode, decimal subtotal, out decimal discount)
    {
        if (string.Equals(discountCode?.Trim(), "SAVE20", StringComparison.OrdinalIgnoreCase)
            && subtotal >= MinimumSubtotal)
        {
            discount = subtotal * DiscountRate;
            return true;
        }

        discount = 0m;
        return false;
    }
}
