using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

public class OrderService : IOrderService
{
    private const decimal TaxRate = 0.0825m;
    private const decimal SaveTenDiscountRate = 0.10m;
    private const decimal SaveTwentyDiscountRate = 0.20m;
    private const decimal SaveTwentyMinimumSubtotal = 500m;
    private const decimal TaxDiscountMinimumSubtotal = 100m;
    private const decimal FreeShippingMinimumSubtotal = 200m;
    private const decimal StandardShippingCost = 5.99m;
    private const decimal ExpressShippingCost = 14.99m;
    private const decimal OvernightShippingCost = 24.99m;
    private const int MaximumOrderProductCount = 50;
    private const int MinimumProductQuantity = 1;
    private const int MaximumProductQuantity = 100;
    private const int MinimumProductId = 1;
    private const int MinimumCustomerNameLength = 2;
    private const int MinimumCustomerPhoneLength = 7;
    private readonly IOrderRepository _orderRepository;
    private readonly ILogger<OrderService> _logger;

    public OrderService(
        IOrderRepository orderRepository,
        ILogger<OrderService> logger)
    {
        _orderRepository = orderRepository;
        _logger = logger;
    }

    public async Task<CreateOrderResult> CreateOrderAsync(
        CreateOrderRequest? request,
        CancellationToken cancellationToken)
    {
        if (request is null)
        {
            return CreateOrderResult.Failure("Request body is required.");
        }

        if (request.Customer is null)
        {
            return CreateOrderResult.Failure("Customer information is required.");
        }

        var customerValidationError = ValidateCustomer(request.Customer);
        if (customerValidationError is not null)
        {
            return CreateOrderResult.Failure(customerValidationError);
        }

        if (request.Products is null)
        {
            return CreateOrderResult.Failure("At least one product is required.");
        }

        var productValidationError = ValidateProductRequests(request.Products);
        if (productValidationError is not null)
        {
            return CreateOrderResult.Failure(productValidationError);
        }

        var customerName = request.Customer.Name.Trim();
        var customerEmail = request.Customer.Email.Trim().ToLowerInvariant();
        var customerPhone = request.Customer.Phone.Trim();

        var products = await _orderRepository.GetProductsByIdsAsync(
            request.Products.Select(item => item.ProductId).ToArray(),
            cancellationToken);
        var productsById = products.ToDictionary(product => product.Id);
        var orderItems = new List<OrderItem>(request.Products.Count);
        var subtotal = 0m;
        var tax = 0m;

        foreach (var requestedProduct in request.Products)
        {
            if (!productsById.TryGetValue(requestedProduct.ProductId, out var product))
            {
                _logger.LogWarning(
                    "Order rejected because product {ProductId} was not found.",
                    requestedProduct.ProductId);
                return CreateOrderResult.Failure(
                    $"Product {requestedProduct.ProductId} was not found.",
                    OrderFailureKind.ProductNotFound);
            }

            if (product.Stock < requestedProduct.Quantity)
            {
                _logger.LogWarning(
                    "Order rejected because product {ProductId} has {AvailableStock} item(s), " +
                    "but {RequestedQuantity} were requested.",
                    product.Id,
                    product.Stock,
                    requestedProduct.Quantity);
                return CreateOrderResult.Failure(
                    "One or more products do not have sufficient stock.",
                    OrderFailureKind.InsufficientStock);
            }

            var lineTotal = product.Price * requestedProduct.Quantity;
            var itemTax = lineTotal * TaxRate;
            subtotal += lineTotal;
            tax += itemTax;

            orderItems.Add(new OrderItem
            {
                ProductId = product.Id,
                ProductName = product.Name,
                UnitPrice = product.Price,
                Quantity = requestedProduct.Quantity,
                LineTotal = lineTotal,
                TaxAmount = itemTax
            });
        }

        var discount = CalculateDiscount(request.DiscountCode, subtotal);
        var shipping = CalculateShipping(request.ShippingMethod, subtotal, request.DiscountCode);

        if (subtotal >= TaxDiscountMinimumSubtotal)
        {
            tax -= discount * TaxRate;
        }

        var order = new Order
        {
            CustomerName = customerName,
            CustomerEmail = customerEmail,
            CustomerPhone = customerPhone,
            DiscountCode = request.DiscountCode,
            Subtotal = subtotal,
            Tax = tax,
            Shipping = shipping,
            Discount = discount,
            Total = Math.Max(0m, subtotal + tax + shipping - discount),
            Status = "Pending",
            CreatedAt = DateTime.UtcNow,
            Items = orderItems
        };

        foreach (var requestedProduct in request.Products)
        {
            productsById[requestedProduct.ProductId].Stock -= requestedProduct.Quantity;
        }

        try
        {
            await _orderRepository.AddOrderAsync(order, cancellationToken);
        }
        catch (DbUpdateConcurrencyException exception)
        {
            _logger.LogWarning(exception, "Product stock changed while placing an order.");
            return CreateOrderResult.Failure(
                "Product stock changed while placing the order. Please try again.",
                OrderFailureKind.ConcurrencyConflict);
        }

        _logger.LogInformation(
            "Created order {OrderId} with {ItemCount} item(s).",
            order.Id,
            order.Items.Count);

        var response = new CreateOrderResponse(
            order.Id,
            order.CustomerName,
            order.CustomerEmail,
            order.Subtotal,
            order.Tax,
            order.Shipping,
            order.Discount,
            order.Total,
            order.Status,
            order.CreatedAt,
            order.Items.Select(item => new OrderItemResponse(
                item.Id,
                item.OrderId,
                item.ProductId,
                item.ProductName,
                item.UnitPrice,
                item.Quantity,
                item.LineTotal,
                item.TaxAmount)).ToArray());

        return CreateOrderResult.Success(response);
    }

    private static decimal CalculateDiscount(string? discountCode, decimal subtotal)
    {
        return discountCode?.Trim().ToUpperInvariant() switch
        {
            "SAVE10" => subtotal * SaveTenDiscountRate,
            "SAVE20" when subtotal >= SaveTwentyMinimumSubtotal =>
                subtotal * SaveTwentyDiscountRate,
            _ => 0m
        };
    }

    private static string? ValidateCustomer(CustomerDetails customer)
    {
        var customerName = customer.Name?.Trim();
        if (string.IsNullOrWhiteSpace(customerName))
        {
            return "Customer name is required.";
        }

        if (customerName.Length < MinimumCustomerNameLength)
        {
            return "Customer name is too short.";
        }

        var email = customer.Email?.Trim();
        if (string.IsNullOrWhiteSpace(email))
        {
            return "Customer email is required.";
        }

        if (!email.Contains('@') || !email.Contains('.'))
        {
            return "Customer email is invalid.";
        }

        var customerPhone = customer.Phone?.Trim();
        if (string.IsNullOrWhiteSpace(customerPhone))
        {
            return "Customer phone is required.";
        }

        if (customerPhone.Length < MinimumCustomerPhoneLength)
        {
            return "Customer phone is invalid.";
        }

        if (customer.Address is null)
        {
            return "Customer address is required.";
        }

        if (string.IsNullOrWhiteSpace(customer.Address.PostalCode))
        {
            return "Postal code is required.";
        }

        return null;
    }

    private static string? ValidateProductRequests(
        IReadOnlyCollection<OrderProductRequest> products)
    {
        if (products.Count == 0)
        {
            return "At least one product is required.";
        }

        if (products.Count > MaximumOrderProductCount)
        {
            return $"You cannot order more than {MaximumOrderProductCount} different products.";
        }

        foreach (var requestedProduct in products)
        {
            if (requestedProduct is null)
            {
                return "Invalid product entry.";
            }

            if (requestedProduct.Quantity < MinimumProductQuantity)
            {
                return "Quantity must be at least 1.";
            }

            if (requestedProduct.Quantity > MaximumProductQuantity)
            {
                return $"Quantity cannot exceed {MaximumProductQuantity} per product.";
            }

            if (requestedProduct.ProductId < MinimumProductId)
            {
                return "Invalid product id.";
            }
        }

        if (products.Select(item => item.ProductId).Distinct().Count() != products.Count)
        {
            return "Duplicate product ids are not allowed.";
        }

        return null;
    }

    private static decimal CalculateShipping(
        string? shippingMethod,
        decimal subtotal,
        string? discountCode)
    {
        if (subtotal >= FreeShippingMinimumSubtotal ||
            string.Equals(discountCode?.Trim(), "FREESHIP", StringComparison.OrdinalIgnoreCase))
        {
            return 0m;
        }

        return shippingMethod?.Trim().ToLowerInvariant() switch
        {
            "express" => ExpressShippingCost,
            "overnight" => OvernightShippingCost,
            _ => StandardShippingCost
        };
    }
}
