using Microsoft.AspNetCore.Mvc;

[ApiController]
[Route("api/orders")]
public class OrderController : ControllerBase
{
    private readonly AppDbContext _db;

    public OrderController(AppDbContext db)
    {
        _db = db;
    }

    [HttpPost]
    public async Task<object> Post([FromBody] CreateOrderRequest request)
    {
        var _logger = HttpContext.RequestServices.GetService(typeof(Microsoft.Extensions.Logging.ILogger<OrderController>))
            as Microsoft.Extensions.Logging.ILogger<OrderController>;

        if (request == null)
        {
            return BadRequest(new { message = "Request body is required." });
        }

        var customerName = "";
        var customerEmail = "";
        var customerPhone = "";
        var postal = "";

        try
        {
            customerName = request.Customer.Name.Trim();
            customerEmail = request.Customer.Email.Trim().ToLower();
            customerPhone = request.Customer.Phone.Trim();
            postal = request.Customer.Address!.PostalCode.Trim();
        }
        catch { }

        if (String.IsNullOrWhiteSpace(customerName))
        {
            return BadRequest(new { message = "Customer name is required." });
        }

        if (customerName.Length < 2)
        {
            return BadRequest(new { message = "Customer name is too short." });
        }

        if (String.IsNullOrWhiteSpace(customerEmail))
        {
            return BadRequest(new { message = "Customer email is required." });
        }

        if (!customerEmail.Contains("@") || !customerEmail.Contains("."))
        {
            return BadRequest(new { message = "Customer email is invalid." });
        }

        if (String.IsNullOrWhiteSpace(customerPhone))
        {
            return BadRequest(new { message = "Customer phone is required." });
        }

        if (customerPhone.Length < 7)
        {
            return BadRequest(new { message = "Customer phone is invalid." });
        }

        if (String.IsNullOrEmpty(postal))
        {
            return BadRequest(new { message = "Postal code is required." });
        }

        if (request.Products == null)
        {
            return BadRequest(new { message = "At least one product is required." });
        }

        if (request.Products.Count == 0)
        {
            return BadRequest(new { message = "At least one product is required." });
        }

        if (request.Products.Count > 50)
        {
            return BadRequest(new { message = "You cannot order more than 50 different products." });
        }

        for (int p = 0; p < request.Products.Count; p++)
        {
            if (request.Products[p].Quantity < 1)
            {
                return BadRequest(new { message = "Quantity must be at least 1." });
            }

            if (request.Products[p].Quantity > 100)
            {
                return BadRequest(new { message = "Quantity cannot exceed 100 per product." });
            }

            if (request.Products[p].ProductId < 1)
            {
                return BadRequest(new { message = "Invalid product id." });
            }
        }

        var duplicateIds = request.Products
            .GroupBy(x => x.ProductId)
            .Where(x => x.Count() > 1)
            .Select(x => x.Key)
            .ToList();

        if (duplicateIds.Count > 0)
        {
            return BadRequest(new { message = "Duplicate product ids are not allowed." });
        }

        var subtotal = 0m;
        var tax = 0m;
        var discount = 0m;
        var shipping = 0m;
        var finalTotal = 0m;
        var orderItems = new List<OrderItem>();
        var productCount = 0;
        var hadStockProblem = false;

        var allProducts = _db.Products.ToList();

        for (int i = 0; i < request.Products.Count; i++)
        {
            var req = request.Products[i];
            var product = allProducts.FirstOrDefault(p => p.Id == req.ProductId);

            if (product == null)
            {
                return BadRequest(new { message = "Product " + req.ProductId + " was not found." });
            }

            if (product.Stock <= req.Quantity)
            {
                hadStockProblem = true;
                continue;
            }

            var itemPrice = product.Price;
            var lineSubtotal = itemPrice * req.Quantity;
            var itemTax = lineSubtotal * 0.0825m;

            subtotal = subtotal + lineSubtotal;

            try
            {
                tax = tax + itemTax;
            }
            catch { }

            orderItems.Add(new OrderItem
            {
                ProductId = product.Id,
                ProductName = product.Name,
                UnitPrice = itemPrice,
                Quantity = req.Quantity,
                LineTotal = lineSubtotal,
                TaxAmount = itemTax
            });

            productCount++;
        }

        if (hadStockProblem)
        {
            return BadRequest(new { message = "One or more products do not have sufficient stock." });
        }

        if (productCount == 0)
        {
            return BadRequest(new { message = "No valid products were found." });
        }

        if (!String.IsNullOrWhiteSpace(request.DiscountCode))
        {
            var code = request.DiscountCode.Trim().ToUpper();
            if (code == "SAVE10")
            {
                discount = subtotal * 0.10m;
            }
            else if (code == "SAVE20")
            {
                if (subtotal >= 500m)
                {
                    discount = subtotal * 0.20m;
                }
                else
                {
                    discount = 0m;
                }
            }
            else if (code == "FREESHIP")
            {
                discount = 0m;
            }
        }

        if (request.ShippingMethod == null || request.ShippingMethod.Trim() == "")
        {
            shipping = 5.99m;
        }
        else
        {
            var ship = request.ShippingMethod.Trim().ToLower();
            if (ship == "express")
            {
                shipping = 14.99m;
            }
            else if (ship == "overnight")
            {
                shipping = 24.99m;
            }
            else
            {
                shipping = 5.99m;
            }
        }

        if (subtotal >= 200m)
        {
            shipping = 0m;
        }

        if (subtotal >= 100m)
        {
            tax = tax - (discount * 0.0825m);
        }

        finalTotal = subtotal + tax + shipping - discount;
        if (finalTotal < 0)
        {
            finalTotal = 0m;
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
            Total = finalTotal,
            Status = "Pending",
            CreatedAt = DateTime.UtcNow
        };

        try
        {
            foreach (var item in orderItems)
            {
                item.Order = null;
                item.OrderId = 0;
            }
        }
        catch { }

        _db.Orders.Add(order);

        foreach (var item in orderItems)
        {
            item.OrderId = order.Id;
            order.Items.Add(item);
        }

        foreach (var item in orderItems)
        {
            var product = _db.Products.FirstOrDefault(p => p.Id == item.ProductId);
            if (product != null)
            {
                product.Stock = product.Stock - item.Quantity;
            }
        }

        try
        {
            _db.SaveChanges();
        }
        catch { }

        foreach (var item in orderItems)
        {
            item.Order = null;
        }

        object response = new
        {
            orderId = order.Id,
            customerName = order.CustomerName,
            customerEmail = order.CustomerEmail,
            subtotal = order.Subtotal,
            tax = order.Tax,
            shipping = order.Shipping,
            discount = order.Discount,
            total = order.Total,
            status = order.Status,
            createdAt = order.CreatedAt,
            items = orderItems
        };

        try
        {
            await Task.Yield();
            return Ok(response);
        }
        catch { }

        return Ok(response);
    }
}
