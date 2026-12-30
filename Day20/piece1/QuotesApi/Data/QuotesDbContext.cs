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

    public DbSet<ProcessedMessage> ProcessedMessages => Set<ProcessedMessage>();

    public DbSet<AuditEntry> AuditEntries => Set<AuditEntry>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<ProcessedMessage>(processed =>
        {
            // The key is what stops one subscription from processing a message twice.
            processed.HasKey(p => new { p.SubscriptionName, p.MessageId });
            // 50 and 128 are Service Bus's limits for these two names.
            processed.Property(p => p.SubscriptionName).HasMaxLength(50);
            processed.Property(p => p.MessageId).HasMaxLength(128);
        });
        modelBuilder.Entity<AuditEntry>(audit =>
        {
            audit.Property(a => a.CreatedByUserId).IsRequired().HasMaxLength(128);
            audit.Property(a => a.MessageId).IsRequired().HasMaxLength(128);
        });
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