public interface IDiscountRule
{
    bool TryCalculate(string? discountCode, decimal subtotal, out decimal discount);
}
