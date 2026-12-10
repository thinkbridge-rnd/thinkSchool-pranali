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
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<QuotesDbContext>();

        // Act
        var applied = await db.Database.GetAppliedMigrationsAsync();
        var pending = await db.Database.GetPendingMigrationsAsync();

        // Assert
        applied.Should().NotBeEmpty();
        pending.Should().BeEmpty();
    }
}
