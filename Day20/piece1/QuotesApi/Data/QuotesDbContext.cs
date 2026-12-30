using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using QuotesApi.Models;

namespace QuotesApi.Data;

public class QuotesDbContext : DbContext
{
    // Neither SQLite nor SQL Server stores whether a DateTime is UTC. A local time is converted
    // before it is saved, and every value read back is marked as UTC.
    private static readonly ValueConverter<DateTime, DateTime> UtcConverter = new(
        value => value.Kind == DateTimeKind.Local ? value.ToUniversalTime() : value,
        value => DateTime.SpecifyKind(value, DateTimeKind.Utc));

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

    public DbSet<OutboxMessage> OutboxMessages => Set<OutboxMessage>();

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
        modelBuilder.Entity<OutboxMessage>(outbox =>
        {
            outbox.Property(o => o.Type).IsRequired().HasMaxLength(100);
            outbox.Property(o => o.Payload).IsRequired();
            outbox.Property(o => o.LastError).HasMaxLength(2000);

            outbox.Property(o => o.CreatedAtUtc).HasConversion(UtcConverter);
            outbox.Property(o => o.NextAttemptAtUtc).HasConversion(UtcConverter);
            outbox.Property(o => o.SentAtUtc).HasConversion(UtcConverter);
            outbox.Property(o => o.LockedUntilUtc).HasConversion(UtcConverter);

            outbox.HasIndex(o => o.EventId).IsUnique();
            // For the relay's search: not sent, due, and not locked by another relay.
            outbox.HasIndex(o => new { o.SentAtUtc, o.NextAttemptAtUtc, o.LockedUntilUtc });

            // Deleting a quote must not delete an event that is still to be published.
            outbox.HasOne<Quote>()
                .WithMany()
                .HasForeignKey(o => o.QuoteId)
                .OnDelete(DeleteBehavior.SetNull);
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