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
