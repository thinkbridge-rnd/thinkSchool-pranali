using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using QuotesApi.Data;
using Quotes.Tests.Integration.Support;

namespace Quotes.Tests.Integration;

public class StartupTests
{
    [Fact]
    public async Task Startup_AppliesAllMigrations()
    {
        // Arrange
        await using var factory = new QuotesApiFactory();
        // Creating a client starts the host, which runs the migrations.
        _ = factory.CreateClient();
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<QuotesDbContext>();

        // Act
        var applied = await db.Database.GetAppliedMigrationsAsync();
        var pending = await db.Database.GetPendingMigrationsAsync();

        // Assert
        // The migrated database must be the test's in-memory one, not the app's default quotes.db file.
        db.Database.GetConnectionString().Should().Contain("Mode=Memory");
        applied.Should().NotBeEmpty();
        pending.Should().BeEmpty();
    }
}
