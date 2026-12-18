using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddOpenApi();
builder.Services.AddControllers();
builder.Services.AddDbContext<AppDbContext>(options =>
    options.UseInMemoryDatabase("OrderRefactoring"));

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.UseHttpsRedirection();
app.MapControllers();

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    if (!db.Products.Any())
    {
        db.Products.AddRange(
            new Product { Id = 1, Name = "Laptop", Sku = "LAP-100", Price = 999.99m, Stock = 25 },
            new Product { Id = 2, Name = "Mouse", Sku = "MOU-200", Price = 29.50m, Stock = 100 },
            new Product { Id = 3, Name = "Keyboard", Sku = "KEY-300", Price = 79.99m, Stock = 50 },
            new Product { Id = 4, Name = "Monitor", Sku = "MON-400", Price = 349.00m, Stock = 20 }
        );
        db.SaveChanges();
    }
}

app.Run();
