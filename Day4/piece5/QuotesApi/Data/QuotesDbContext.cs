using Microsoft.EntityFrameworkCore;
using QuotesApi.Models;

namespace QuotesApi.Data;

public class QuotesDbContext : DbContext
{
    public QuotesDbContext(DbContextOptions<QuotesDbContext> options)
        : base(options)
    {
    }

    // Lets a subclass (SqlServerQuotesDbContext) pass its own options up.
    protected QuotesDbContext(DbContextOptions options)
        : base(options)
    {
    }

    public DbSet<Quote> Quotes => Set<Quote>();

    public DbSet<Collection> Collections => Set<Collection>();

    public DbSet<User> Users => Set<User>();

    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Quote>(quote =>
        {
            quote.Property(q => q.CreatedByUserId).HasMaxLength(128);
        });
        modelBuilder.Entity<RefreshToken>(token =>
        {
            token.Property(t => t.TokenHash).IsRequired().HasMaxLength(64);
            token.Property(t => t.ReplacedByToken).HasMaxLength(64);
            token.HasIndex(t => t.TokenHash).IsUnique();
            token.HasIndex(t => t.FamilyId);
            token.HasOne<User>().WithMany().HasForeignKey(t => t.UserId);
        });
        modelBuilder.Entity<User>(user =>
        {
            user.Property(u => u.Email).IsRequired().HasMaxLength(254);
            user.Property(u => u.PasswordHash).IsRequired();
            user.Property(u => u.Scopes).IsRequired().HasMaxLength(512);
            user.HasIndex(u => u.Email).IsUnique();
        });
        modelBuilder.Entity<Collection>(collection =>
        {
            collection.Property(c => c.Name)
                .IsRequired()
                .HasMaxLength(80);

            collection.Property(c => c.OwnerId)
                .IsRequired()
                .HasMaxLength(512);

            collection.Property(c => c.Version).IsConcurrencyToken();

            collection.OwnsMany(c => c.Items, item =>
            {
                item.ToTable("CollectionItems");
                item.WithOwner().HasForeignKey("CollectionId");
                item.HasKey("CollectionId", nameof(CollectionItem.QuoteId));
                item.Property(i => i.QuoteId).ValueGeneratedNever();
                item.Property(i => i.AddedAt).IsRequired();
            });

            collection.Navigation(c => c.Items)
                .HasField("_items")
                .UsePropertyAccessMode(PropertyAccessMode.Field);
        });
    }
}