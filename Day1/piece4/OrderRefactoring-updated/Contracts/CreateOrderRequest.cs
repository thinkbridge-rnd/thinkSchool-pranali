public class CreateOrderRequest
{
    public CustomerDetails Customer { get; set; } = new();
    public List<OrderProductRequest> Products { get; set; } = new();
    public string? DiscountCode { get; set; }
    public string? ShippingMethod { get; set; }
}

public class CustomerDetails
{
    public string Name { get; set; } = "";
    public string Email { get; set; } = "";
    public string Phone { get; set; } = "";
    public ShippingAddress? Address { get; set; }
}

public class ShippingAddress
{
    public string AddressLine1 { get; set; } = "";
    public string AddressLine2 { get; set; } = "";
    public string City { get; set; } = "";
    public string State { get; set; } = "";
    public string PostalCode { get; set; } = "";
    public string Country { get; set; } = "";
}

public class OrderProductRequest
{
    public int ProductId { get; set; }
    public int Quantity { get; set; }
}
