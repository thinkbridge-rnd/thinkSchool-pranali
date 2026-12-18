public class SaveTenDiscountRule : IDiscountRule
{
    private const decimal DiscountRate = 0.10m;

    public bool TryCalculate(string? discountCode, decimal subtotal, out decimal discount)
    {
        if (string.Equals(discountCode?.Trim(), "SAVE10", StringComparison.OrdinalIgnoreCase))
        {
            discount = subtotal * DiscountRate;
            return true;
        }

        discount = 0m;
        return false;
    }
}
