# Day 1 – Piece 4: Refactor a God-Method Controller

[![Day 1 Piece 4 tests](https://github.com/pranaliwalekar29/thinkSchool-day1/actions/workflows/day1-order-tests.yml/badge.svg)](https://github.com/pranaliwalekar29/thinkSchool-day1/actions/workflows/day1-order-tests.yml)

- **Repository:** https://github.com/pranaliwalekar29/thinkSchool-day1
- **This piece:** https://github.com/pranaliwalekar29/thinkSchool-day1/tree/main/Day1/piece4
- **CI runs:** https://github.com/pranaliwalekar29/thinkSchool-day1/actions/workflows/day1-order-tests.yml

## Objective

1. Generate a deliberately bad, roughly 300-line `OrderController.cs` with one `POST /api/orders` action, and keep the prompt next to the original code.
2. Document at least 10 distinct code smells in `REFACTOR_NOTES.md`, each with an observation, a consequence and a fix.
3. Refactor into controller, service and repository layers with dependency injection, narrow exception handling, async code with cancellation tokens and typed responses. Add three unit tests and one `WebApplicationFactory` integration test.

## Folder structure

| Path | Contents |
|---|---|
| `OrderRefactoring/initial_prompt.md` | The prompt used to generate the original code |
| `OrderRefactoring/original/` | The original generated code, unchanged (`OrderController.cs` is 318 lines) |
| `OrderRefactoring/REFACTOR_NOTES.md` | 13 code smells with observation, consequence, fix and line numbers |
| `OrderRefactoring-updated/` | The refactored API: `Controllers/`, `Services/`, `Repositories/`, `Contracts/` |
| `OrderRefactoring.Tests/` | 3 unit tests (`OrderServiceTests.cs`) and 1 integration test (`OrdersApiTests.cs`) |
| `/.github/workflows/day1-order-tests.yml` | CI: restores, builds and runs the tests on every change to this piece |

## Tests

```powershell
dotnet test Day1/piece4/OrderRefactoring.Tests/OrderRefactoring.Tests.csproj
```

| Test | What it checks |
|---|---|
| `CreateOrderAsync_RejectsQuantityAboveAvailableStock` | An order larger than the stock fails and nothing is saved |
| `CreateOrderAsync_AllowsPurchaseOfExactAvailableStock` | Ordering exactly the remaining stock succeeds (the off-by-one bug) |
| `CreateOrderAsync_CalculatesTotalsAndHonorsDiscountShippingRules` | Subtotal, tax, SAVE10, express shipping and FREESHIP totals |
| `PostOrders_AllowsOrderingEntireStockAndPersistsOrder` (integration) | Through the real HTTP pipeline: ordering the entire stock returns 200 and saves the order, a second identical order returns 409, and a stale stock update raises a concurrency exception |

The integration test targets the refactored API and does not compile against the original project, because the original has no typed response or service layer. In behaviour, the original rejects the same exact-stock order with `400`, because of the `<=` check at line 139 of the original controller.

The test project references `OrderRefactoring-updated`. Both projects use the same file name, `OrderRefactoring.csproj`, so the folder in the reference decides which one is tested.

---

## Original AI prompt

Copied from `OrderRefactoring/initial_prompt.md`.

````markdown
# Generate a Legacy Order API for a Refactoring Exercise

I want you to act as a developer who has inherited an old order-management application and needs to recreate one of its poorly written components.

Generate a C# file named `OrderController.cs` for an ASP.NET Core 10 application. The idea is to simulate code that was written a couple of years ago, when the original developer was more focused on getting things working than maintaining clean architecture.

I want the code to look like something you might realistically find in an older production project, not something that has been intentionally broken just for demonstration purposes.

### What the API should do

Create a single, large `POST /api/orders` endpoint that handles the complete order-placement process.

It should:

- Accept customer details and a list of products with their quantities.
- Check whether the customer information is valid.
- Verify that the requested products exist and have sufficient stock.
- Calculate individual item prices, totals, taxes and the final order amount.
- Save the order and its associated items to the database.
- Return an appropriate HTTP response containing the order details.

Use Entity Framework Core for database operations and include supporting entities such as `Order`, `OrderItem` and `Product`.

### How I want the code to be written

The main endpoint should be approximately 300 lines long. Keep most of the implementation inside this one endpoint rather than separating responsibilities into different classes.

For this exercise, I specifically want to simulate the kind of code that becomes difficult to maintain over time. Include the following problems naturally:

1. Put business logic, database operations, request validation and HTTP response handling together in the same endpoint.
2. Use EF Core directly inside the endpoint instead of using a repository.
3. Include four empty `catch { }` blocks that silently ignore exceptions.
4. Use synchronous database operations such as `ToList()`, `FirstOrDefault()` and `SaveChanges()` even though the endpoint itself is asynchronous.
5. Return `object` instead of defining a proper response type.
6. Repeat some validation and calculation logic instead of reusing common methods.
7. Include hardcoded values and magic numbers for things such as tax rates, stock limits or order conditions.
8. Use inconsistent variable names and formatting in a few places.
9. Include at least one subtle off-by-one error.
10. Include at least one potential null-reference exception.
11. Keep error handling and logging inadequate.
12. Avoid proper separation of responsibilities and clean architectural patterns.

Make the mistakes realistic. I don't want every line to look obviously wrong; some problems should be subtle enough that another developer would need to read the code carefully to identify them.

### Project constraints

- Target ASP.NET Core 10 and C#.
- Keep the main implementation in `OrderController.cs`.
- Use a single `POST /api/orders` endpoint.
- Include realistic supporting models and database-related code where needed.
- Do not add unit tests or integration tests for the original implementation.
- Do not introduce a Service or Repository layer in the initial version.
- Do not refactor, clean up, or improve the generated code.

### Important

This is the original legacy implementation for a refactoring assignment. I will be reviewing and improving it separately, so please preserve all the intentional code smells.

Generate the complete implementation, with approximately 300 lines in the main endpoint.

Save the generated code as `OrderController.cs`. If additional supporting files are required to make the example understandable, generate them separately without changing the intentionally poor design of the main endpoint.

Do not explain the problems or suggest improvements yet. I only need the original code in its deliberately messy state.

````

## Original `OrderController.cs`

Copied unchanged from `OrderRefactoring/original/OrderController.cs`. To match the line numbers in the notes, view it [on GitHub with line numbers](https://github.com/pranaliwalekar29/thinkSchool-day1/blob/main/Day1/piece4/OrderRefactoring/original/OrderController.cs).

```csharp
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
```

## REFACTOR_NOTES.md

Copied from `OrderRefactoring/REFACTOR_NOTES.md` (headings moved down two levels to fit this page).

### Refactor notes: `OrderController.cs`

The original controller (`original/OrderController.cs`, 318 lines) handles the whole order process in one `POST /api/orders` action. Validation, pricing, discounts, shipping, database access and HTTP responses are all mixed together, which makes the code hard to read, test and change safely.

The refactoring goal is to separate these responsibilities into a controller, a service and a repository connected through dependency injection. It also makes the code asynchronous end to end, replaces empty catch blocks with narrow exception handling, and returns typed responses. The business rules for stock, pricing, discounts and shipping stay the same, apart from fixing the bugs described below.

All line numbers refer to `original/OrderController.cs`.

---

#### 1. God method

- **Observation:** The `Post` action (lines 14–317) validates the customer and products, loads products, checks stock, calculates prices, tax, discounts and shipping, saves the order, updates stock and builds the HTTP response. The controller also uses `AppDbContext` directly (lines 7–11, 127, 266, 276, 285).
- **Consequence:** A business rule cannot be tested without running the whole HTTP and database flow, and a change to one rule (for example shipping) can break an unrelated part of the same method.
- **Fix:** Split the code into layers connected through dependency injection: `OrderController` handles HTTP only, `OrderService` holds the validation and pricing rules, and `OrderRepository` handles all EF Core access.

#### 2. Synchronous EF Core calls inside an async action

- **Observation:** The action is `async`, but it uses the synchronous `ToList()` (line 127), `FirstOrDefault()` on the database (line 276) and `SaveChanges()` (line 285). The only `await` is `Task.Yield()` (line 311), which does no real work.
- **Consequence:** Each database call blocks a server thread while it waits. Under load, the thread pool runs out of threads and every request slows down.
- **Fix:** Use `ToListAsync`, `SaveChangesAsync` and the other async EF Core methods, pass a `CancellationToken` from the controller down to the repository, and remove `Task.Yield()`.

#### 3. Five empty catch blocks

- **Observation:** There are five `catch { }` blocks that ignore every exception: lines 37, 155, 264, 287 and 314. (The original prompt asked for four; the generated code contains five.)
- **Consequence:** Failures disappear without a log entry. The worst case is line 287: if `SaveChanges()` fails, the order is not saved, yet the API still returns `200 OK` with `orderId` 0.
- **Fix:** Remove the catches that protect code that cannot fail (lines 155, 264, 314). Replace the null handling at line 37 with explicit checks (smell 4). Around saving, catch only `DbUpdateConcurrencyException`, log it and return `409 Conflict`. Let any other exception reach the framework's exception handler.

#### 4. Null dereferences

- **Observation:** Lines 32–35 read `request.Customer.Name`, `Email`, `Phone` and `Address!.PostalCode` without checking that `Customer` or `Address` exist; the `!` operator also hides the compiler's null warning. A thrown `NullReferenceException` is swallowed by the catch at line 37. Line 91 reads `request.Products[p].Quantity` without checking that the item is not `null`.
- **Consequence:** Validation works only because a swallowed exception leaves the fields empty, so the error message depends on which line happened to throw. A request such as `"products": [null]` is not caught at all and causes an unhandled `500` error.
- **Fix:** Check `Customer`, `Address` and each product entry for `null` explicitly, and return a `400` with a clear message.

#### 5. Off-by-one stock check

- **Observation:** Line 139 rejects an item when `product.Stock <= req.Quantity`.
- **Consequence:** A customer cannot buy the exact remaining stock. Ordering 100 units when 100 are in stock is rejected.
- **Fix:** Reject only when `product.Stock < req.Quantity`. The integration test orders the exact remaining stock to prove this.

#### 6. Untyped responses

- **Observation:** The action returns `Task<object>` (line 15) and builds an anonymous response object (lines 294–307) that contains the EF entities themselves (`items = orderItems`, line 306). Errors are anonymous `new { message = ... }` objects (lines 22–177), all returned as `400 Bad Request`, including "product not found" (line 136) and "insufficient stock" (line 172).
- **Consequence:** Clients get no documented contract, database entities leak into the API, and a client cannot tell a validation error from a missing product or a stock problem by the status code.
- **Fix:** Return `ActionResult<CreateOrderResponse>` with dedicated response records, and use `ProblemDetails` with `400` for invalid input, `404` for an unknown product and `409` for insufficient stock or a concurrency conflict.

#### 7. Logger resolved by hand and never used

- **Observation:** Lines 17–18 fetch `ILogger<OrderController>` from `HttpContext.RequestServices` inside the action, and the logger is never used afterwards.
- **Consequence:** The dependency is hidden from the constructor, so tests cannot supply it. Because nothing is logged, failures (including the ones swallowed by the empty catches) leave no trace.
- **Fix:** Inject `ILogger<OrderService>` through the constructor and log meaningful events, such as a concurrency conflict.

#### 8. Magic numbers

- **Observation:** Business values are written directly in the code: the product limit `50` (line 84), the quantity limit `100` (line 96), the tax rate `0.0825m` (lines 147 and 232), the SAVE20 minimum `500m` (line 189), shipping costs `5.99m`, `14.99m` and `24.99m` (lines 206, 213, 217, 221), the free-shipping threshold `200m` (line 225) and the tax-on-discount threshold `100m` (line 230).
- **Consequence:** Changing a rate means finding every copy. The tax rate already appears twice, so one copy can easily be updated and the other forgotten.
- **Fix:** Move the values into named constants in `OrderService`, such as `TaxRate`, `FreeShippingMinimumSubtotal` and `StandardShippingCost`.

#### 9. FREESHIP code has no effect

- **Observation:** For the `FREESHIP` code, lines 198–201 set `discount = 0m` and never change the shipping charge.
- **Consequence:** A customer who enters a valid free-shipping code is still charged shipping, unless the subtotal happens to reach the free-shipping threshold.
- **Fix:** Set shipping to `0` when the `FREESHIP` code is used. A unit test checks that an express order with `FREESHIP` has no shipping cost.

#### 10. Inefficient product loading

- **Observation:** Line 127 loads the entire `Products` table with `_db.Products.ToList()`, even though only the ordered products are needed. Lines 274–281 then query the database again, once for each ordered item, to update stock.
- **Consequence:** The request gets slower as the catalogue grows, and the number of queries grows with the number of items in the order (the "N+1 queries" problem).
- **Fix:** Load only the requested products in one query (`GetProductsByIdsAsync`), and update stock on those already loaded entities.

#### 11. No concurrency control on stock

- **Observation:** Stock is checked against products loaded at line 127 (check at line 139) and reduced later (line 279) without any concurrency check. Any save failure is swallowed (line 287).
- **Consequence:** Two orders placed at the same time can both pass the stock check and oversell the product.
- **Fix:** Mark `Product.Stock` as a concurrency token so EF Core detects a stale update, catch `DbUpdateConcurrencyException` and return `409 Conflict`.

#### 12. Duplicated logic

- **Observation:** Lines 74–77 and 79–82 are two separate checks that return the same message, "At least one product is required." The standard shipping cost `5.99m` is set in two branches (lines 206 and 221).
- **Consequence:** When a rule or message changes, one copy can be updated while the other is forgotten, so the behaviour drifts apart.
- **Fix:** Combine the product checks into one condition, and use a single fallback for standard shipping.

#### 13. Dead and misleading code

- **Observation:** Lines 256–264 reset `Order` and `OrderId` on new items that never had them set. Lines 268–272 set `item.OrderId = order.Id` before the order is saved, when `order.Id` is still `0`. Lines 289–292 clear `item.Order` after saving only so that the entities can be serialized in the response.
- **Consequence:** Readers spend time working out what this code is for, and it hides the real intent. The workaround at lines 289–292 is only needed because entities are returned directly (smell 6).
- **Fix:** Remove the dead code, let EF Core set the foreign keys when the order is saved, and map the saved entities to response records.
