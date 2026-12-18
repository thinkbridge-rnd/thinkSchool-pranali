# Refactor notes: `OrderController.cs`

The original controller (`original/OrderController.cs`, 318 lines) handles the whole order process in one `POST /api/orders` action. Validation, pricing, discounts, shipping, database access and HTTP responses are all mixed together, which makes the code hard to read, test and change safely.

The refactoring goal is to separate these responsibilities into a controller, a service and a repository connected through dependency injection. It also makes the code asynchronous end to end, replaces empty catch blocks with narrow exception handling, and returns typed responses. The business rules for stock, pricing, discounts and shipping stay the same, apart from fixing the bugs described below.

All line numbers refer to `original/OrderController.cs`.

---

## 1. God method

- **Observation:** The `Post` action (lines 14–317) validates the customer and products, loads products, checks stock, calculates prices, tax, discounts and shipping, saves the order, updates stock and builds the HTTP response. The controller also uses `AppDbContext` directly (lines 7–11, 127, 266, 276, 285).
- **Consequence:** A business rule cannot be tested without running the whole HTTP and database flow, and a change to one rule (for example shipping) can break an unrelated part of the same method.
- **Fix:** Split the code into layers connected through dependency injection: `OrderController` handles HTTP only, `OrderService` holds the validation and pricing rules, and `OrderRepository` handles all EF Core access.

## 2. Synchronous EF Core calls inside an async action

- **Observation:** The action is `async`, but it uses the synchronous `ToList()` (line 127), `FirstOrDefault()` on the database (line 276) and `SaveChanges()` (line 285). The only `await` is `Task.Yield()` (line 311), which does no real work.
- **Consequence:** Each database call blocks a server thread while it waits. Under load, the thread pool runs out of threads and every request slows down.
- **Fix:** Use `ToListAsync`, `SaveChangesAsync` and the other async EF Core methods, pass a `CancellationToken` from the controller down to the repository, and remove `Task.Yield()`.

## 3. Five empty catch blocks

- **Observation:** There are five `catch { }` blocks that ignore every exception: lines 37, 155, 264, 287 and 314. (The original prompt asked for four; the generated code contains five.)
- **Consequence:** Failures disappear without a log entry. The worst case is line 287: if `SaveChanges()` fails, the order is not saved, yet the API still returns `200 OK` with `orderId` 0.
- **Fix:** Remove the catches that protect code that cannot fail (lines 155, 264, 314). Replace the null handling at line 37 with explicit checks (smell 4). Around saving, catch only `DbUpdateConcurrencyException`, log it and return `409 Conflict`. Let any other exception reach the framework's exception handler.

## 4. Null dereferences

- **Observation:** Lines 32–35 read `request.Customer.Name`, `Email`, `Phone` and `Address!.PostalCode` without checking that `Customer` or `Address` exist; the `!` operator also hides the compiler's null warning. A thrown `NullReferenceException` is swallowed by the catch at line 37. Line 91 reads `request.Products[p].Quantity` without checking that the item is not `null`.
- **Consequence:** Validation works only because a swallowed exception leaves the fields empty, so the error message depends on which line happened to throw. A request such as `"products": [null]` is not caught at all and causes an unhandled `500` error.
- **Fix:** Check `Customer`, `Address` and each product entry for `null` explicitly, and return a `400` with a clear message.

## 5. Off-by-one stock check

- **Observation:** Line 139 rejects an item when `product.Stock <= req.Quantity`.
- **Consequence:** A customer cannot buy the exact remaining stock. Ordering 100 units when 100 are in stock is rejected.
- **Fix:** Reject only when `product.Stock < req.Quantity`. The integration test orders the exact remaining stock to prove this.

## 6. Untyped responses

- **Observation:** The action returns `Task<object>` (line 15) and builds an anonymous response object (lines 294–307) that contains the EF entities themselves (`items = orderItems`, line 306). Errors are anonymous `new { message = ... }` objects (lines 22–177), all returned as `400 Bad Request`, including "product not found" (line 136) and "insufficient stock" (line 172).
- **Consequence:** Clients get no documented contract, database entities leak into the API, and a client cannot tell a validation error from a missing product or a stock problem by the status code.
- **Fix:** Return `ActionResult<CreateOrderResponse>` with dedicated response records, and use `ProblemDetails` with `400` for invalid input, `404` for an unknown product and `409` for insufficient stock or a concurrency conflict.

## 7. Logger resolved by hand and never used

- **Observation:** Lines 17–18 fetch `ILogger<OrderController>` from `HttpContext.RequestServices` inside the action, and the logger is never used afterwards.
- **Consequence:** The dependency is hidden from the constructor, so tests cannot supply it. Because nothing is logged, failures (including the ones swallowed by the empty catches) leave no trace.
- **Fix:** Inject `ILogger<OrderService>` through the constructor and log meaningful events, such as a concurrency conflict.

## 8. Magic numbers

- **Observation:** Business values are written directly in the code: the product limit `50` (line 84), the quantity limit `100` (line 96), the tax rate `0.0825m` (lines 147 and 232), the SAVE20 minimum `500m` (line 189), shipping costs `5.99m`, `14.99m` and `24.99m` (lines 206, 213, 217, 221), the free-shipping threshold `200m` (line 225) and the tax-on-discount threshold `100m` (line 230).
- **Consequence:** Changing a rate means finding every copy. The tax rate already appears twice, so one copy can easily be updated and the other forgotten.
- **Fix:** Move the values into named constants in `OrderService`, such as `TaxRate`, `FreeShippingMinimumSubtotal` and `StandardShippingCost`.

## 9. FREESHIP code has no effect

- **Observation:** For the `FREESHIP` code, lines 198–201 set `discount = 0m` and never change the shipping charge.
- **Consequence:** A customer who enters a valid free-shipping code is still charged shipping, unless the subtotal happens to reach the free-shipping threshold.
- **Fix:** Set shipping to `0` when the `FREESHIP` code is used. A unit test checks that an express order with `FREESHIP` has no shipping cost.

## 10. Inefficient product loading

- **Observation:** Line 127 loads the entire `Products` table with `_db.Products.ToList()`, even though only the ordered products are needed. Lines 274–281 then query the database again, once for each ordered item, to update stock.
- **Consequence:** The request gets slower as the catalogue grows, and the number of queries grows with the number of items in the order (the "N+1 queries" problem).
- **Fix:** Load only the requested products in one query (`GetProductsByIdsAsync`), and update stock on those already loaded entities.

## 11. No concurrency control on stock

- **Observation:** Stock is checked against products loaded at line 127 (check at line 139) and reduced later (line 279) without any concurrency check. Any save failure is swallowed (line 287).
- **Consequence:** Two orders placed at the same time can both pass the stock check and oversell the product.
- **Fix:** Mark `Product.Stock` as a concurrency token so EF Core detects a stale update, catch `DbUpdateConcurrencyException` and return `409 Conflict`.

## 12. Duplicated logic

- **Observation:** Lines 74–77 and 79–82 are two separate checks that return the same message, "At least one product is required." The standard shipping cost `5.99m` is set in two branches (lines 206 and 221).
- **Consequence:** When a rule or message changes, one copy can be updated while the other is forgotten, so the behaviour drifts apart.
- **Fix:** Combine the product checks into one condition, and use a single fallback for standard shipping.

## 13. Dead and misleading code

- **Observation:** Lines 256–264 reset `Order` and `OrderId` on new items that never had them set. Lines 268–272 set `item.OrderId = order.Id` before the order is saved, when `order.Id` is still `0`. Lines 289–292 clear `item.Order` after saving only so that the entities can be serialized in the response.
- **Consequence:** Readers spend time working out what this code is for, and it hides the real intent. The workaround at lines 289–292 is only needed because entities are returned directly (smell 6).
- **Fix:** Remove the dead code, let EF Core set the foreign keys when the order is saved, and map the saved entities to response records.
