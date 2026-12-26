using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using QuotesApi.Data;
using Quotes.Tests.Integration.Support;

namespace Quotes.Tests.Integration;

[Collection(SqlServerCollection.Name)]
public class StartupTests
{
    private readonly SqlServerFixture _sql;

    public StartupTests(SqlServerFixture sql) => _sql = sql;

    [Fact]
    public async Task Startup_AppliesAllMigrations()
    {
        // Arrange
        await using var factory = new QuotesApiFactory(_sql);
        // Creating a client starts the host, which runs the migrations.
        _ = factory.CreateClient();
        // The app's own DbContext, from the app's own service container: what the endpoints use.
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<QuotesDbContext>();

        // Act
        var applied = await db.Database.GetAppliedMigrationsAsync();
        var pending = await db.Database.GetPendingMigrationsAsync();

        // Assert
        // Real SQL Server, not SQLite: the provider, the context type, and this test's own database.
        db.Database.IsSqlServer().Should().BeTrue();
        db.Should().BeOfType<SqlServerQuotesDbContext>();
        db.Database.GetDbConnection().Database.Should().StartWith("quotes_");

        // The SQL Server migration set was applied (the SQLite set cannot run on SQL Server).
        applied.Should().Contain("20261210045116_InitialSqlServer");
        // EF puts the creation time in front of the name, so only the name is checked.
        applied.Should().Contain(migration => migration.EndsWith("_MakeCollectionOwnerIdString"));
        pending.Should().BeEmpty();
    }
}
