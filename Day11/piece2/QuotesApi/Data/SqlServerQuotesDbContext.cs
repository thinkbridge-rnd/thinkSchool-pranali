using Microsoft.EntityFrameworkCore;
using QuotesApi.Models;

namespace QuotesApi.Data;

// Same model as QuotesDbContext, but its migrations (Migrations/SqlServer) use SQL Server column types.
// The SQLite migrations cannot run on SQL Server, so each provider keeps its own set.
//
// Piece 2 changes, SQL Server only (SQLite supports descending index keys, but it has no INCLUDE syntax):
//   1. Quote.Author becomes nvarchar(100) instead of nvarchar(max). SQL Server cannot index nvarchar(max).
//      100 matches CreateQuoteRequest's [StringLength(100)], so the API already rejects longer authors.
//   2. A composite index for "one author's latest quotes": (Author, CreatedAt DESC, Id DESC) INCLUDE (Text).
//      It is created by the migration generated in Migrations/SqlServer (see EXERCISE.md, step 3).
public class SqlServerQuotesDbContext : QuotesDbContext
{
    public SqlServerQuotesDbContext(DbContextOptions<SqlServerQuotesDbContext> options)
        : base(options)
    {
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<Quote>(quote =>
        {
            quote.Property(q => q.Author).HasMaxLength(100);

            quote.HasIndex(q => new { q.Author, q.CreatedAt, q.Id })
                .IsDescending(false, true, true)
                .IncludeProperties(q => q.Text)
                .HasDatabaseName("IX_Quotes_Author_CreatedAt_Id");
        });
    }
}
