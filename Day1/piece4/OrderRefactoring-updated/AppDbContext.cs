using Microsoft.EntityFrameworkCore;

public class AppDbContext : DbContext
{
    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options)
    {
    }

    public DbSet<Order> Orders => Set<Order>();
    public DbSet<OrderItem> OrderItems => Set<OrderItem>();
    public DbSet<Product> Products => Set<Product>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Order>()
            .HasMany(o => o.Items)
            .WithOne(i => i.Order)
            .HasForeignKey(i => i.OrderId);

        modelBuilder.Entity<Product>().Property(p => p.Price).HasPrecision(18, 2);
        modelBuilder.Entity<Product>().Property(p => p.Stock).IsConcurrencyToken();
        modelBuilder.Entity<Order>().Property(o => o.Subtotal).HasPrecision(18, 2);
        modelBuilder.Entity<Order>().Property(o => o.Tax).HasPrecision(18, 2);
        modelBuilder.Entity<Order>().Property(o => o.Shipping).HasPrecision(18, 2);
        modelBuilder.Entity<Order>().Property(o => o.Discount).HasPrecision(18, 2);
        modelBuilder.Entity<Order>().Property(o => o.Total).HasPrecision(18, 2);
        modelBuilder.Entity<OrderItem>().Property(i => i.UnitPrice).HasPrecision(18, 2);
        modelBuilder.Entity<OrderItem>().Property(i => i.LineTotal).HasPrecision(18, 2);
        modelBuilder.Entity<OrderItem>().Property(i => i.TaxAmount).HasPrecision(18, 2);
    }
}
