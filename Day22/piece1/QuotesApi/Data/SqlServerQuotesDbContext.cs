using Microsoft.EntityFrameworkCore;

namespace QuotesApi.Data;

// Same model as QuotesDbContext, but its migrations (Migrations/SqlServer) use SQL Server column types.
// The SQLite migrations cannot run on SQL Server, so each provider keeps its own set.
public class SqlServerQuotesDbContext : QuotesDbContext
{
    public SqlServerQuotesDbContext(DbContextOptions<SqlServerQuotesDbContext> options)
        : base(options)
    {
    }
}
