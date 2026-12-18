using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddOpenApi();
builder.Services.AddControllers();
builder.Services.AddProblemDetails();
builder.Services.AddDbContext<AppDbContext>(options =>
    options.UseInMemoryDatabase("OrderRefactoring"));
builder.Services.AddScoped<IOrderRepository, OrderRepository>();
builder.Services.AddSingleton<IDiscountRule, SaveTenDiscountRule>();
builder.Services.AddSingleton<IDiscountRule, SaveTwentyDiscountRule>();
// Shipping rules are checked in registration order: Free first. No match falls back to the default in OrderService.
builder.Services.AddSingleton<IShippingRule, FreeShippingRule>();
builder.Services.AddSingleton<IShippingRule, ExpressShippingRule>();
builder.Services.AddSingleton<IShippingRule, OvernightShippingRule>();
builder.Services.AddScoped<IOrderService, OrderService>();

var app = builder.Build();

app.UseExceptionHandler();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.UseHttpsRedirection();
app.MapControllers();

await using (var scope = app.Services.CreateAsyncScope())
{
    var orderRepository = scope.ServiceProvider.GetRequiredService<IOrderRepository>();
    await orderRepository.EnsureSampleProductsAsync(CancellationToken.None);
}

app.Run();

public partial class Program
{
}
