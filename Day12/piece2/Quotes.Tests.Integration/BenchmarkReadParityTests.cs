using System.Diagnostics;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using QuotesApi.Application.Quotes.Queries.GetQuoteDetails;
using QuotesApi.Application.Quotes.Queries.GetQuoteDetailsDapper;
using QuotesApi.Data;
using Xunit.Abstractions;

namespace Quotes.Tests.Integration;

// Compares the EF Core and Dapper read handlers directly against the quotes_benchmark database.
// Read-only: nothing is inserted, updated or deleted.
// Remove the Skip argument and set QUOTES_BENCHMARK_CONNECTION before running.
public class BenchmarkReadParityTests
{
    private const string ConnectionStringVariable = "QUOTES_BENCHMARK_CONNECTION";

    private readonly ITestOutputHelper _output;

    public BenchmarkReadParityTests(ITestOutputHelper output) => _output = output;

    [Fact]
    public async Task GetQuoteDetails_EfAndDapper_ReturnSameQuoteForId1()
    {
        // Arrange
        await using var db = CreateDbContext();

        var efHandler = new GetQuoteDetailsQueryHandler(
            db, NullLogger<GetQuoteDetailsQueryHandler>.Instance);
        var dapperHandler = new GetQuoteDetailsDapperQueryHandler(
            db, NullLogger<GetQuoteDetailsDapperQueryHandler>.Instance);

        // Act
        // Sequential calls: a DbContext must not be used by two calls at the same time.
        var efResult = await efHandler.Handle(new GetQuoteDetailsQuery(1), CancellationToken.None);
        var dapperResult = await dapperHandler.Handle(
            new GetQuoteDetailsDapperQuery(1), CancellationToken.None);

        // Assert
        efResult.Should().NotBeNull("quote 1 must exist in quotes_benchmark");
        dapperResult.Should().NotBeNull("quote 1 must exist in quotes_benchmark");

        var ef = efResult!;
        var dapper = dapperResult!;

        dapper.Id.Should().Be(ef.Id);
        dapper.Author.Should().Be(ef.Author);
        dapper.Text.Should().Be(ef.Text);
        dapper.CreatedByUserId.Should().Be(ef.CreatedByUserId);

        // Checked separately: DateTimeOffset equality compares the instant only,
        // so the offset is asserted on its own.
        dapper.CreatedAt.Should().Be(ef.CreatedAt);
        dapper.CreatedAt.Offset.Should().Be(ef.CreatedAt.Offset);
    }

    [Fact]
    public async Task GetQuoteDetails_EfAndDapper_ReturnNullForMissingId()
    {
        // Arrange
        await using var db = CreateDbContext();

        var efHandler = new GetQuoteDetailsQueryHandler(
            db, NullLogger<GetQuoteDetailsQueryHandler>.Instance);
        var dapperHandler = new GetQuoteDetailsDapperQueryHandler(
            db, NullLogger<GetQuoteDetailsDapperQueryHandler>.Instance);

        // Act
        var efResult = await efHandler.Handle(
            new GetQuoteDetailsQuery(int.MaxValue), CancellationToken.None);
        var dapperResult = await dapperHandler.Handle(
            new GetQuoteDetailsDapperQuery(int.MaxValue), CancellationToken.None);

        // Assert
        efResult.Should().BeNull();
        dapperResult.Should().BeNull();
    }

    [Fact]
    public async Task GetQuoteDetails_EfAndDapper_PerformanceComparison()
    {
        const int warmUpCalls = 20;
        const int measuredCalls = 200;

        // Arrange
        await using var db = CreateDbContext();

        var efHandler = new GetQuoteDetailsQueryHandler(
            db, NullLogger<GetQuoteDetailsQueryHandler>.Instance);
        var dapperHandler = new GetQuoteDetailsDapperQueryHandler(
            db, NullLogger<GetQuoteDetailsDapperQueryHandler>.Instance);

        var efQuery = new GetQuoteDetailsQuery(1);
        var dapperQuery = new GetQuoteDetailsDapperQuery(1);

        // Warm up both handlers before measuring.
        for (var i = 0; i < warmUpCalls; i++)
        {
            await efHandler.Handle(efQuery, CancellationToken.None);
            await dapperHandler.Handle(dapperQuery, CancellationToken.None);
        }

        // Act
        // Calls alternate EF, Dapper, EF, Dapper... one at a time. Each call is timed on its own.
        var efElapsed = TimeSpan.Zero;
        var dapperElapsed = TimeSpan.Zero;
        var stopwatch = new Stopwatch();

        QuoteDetailsReadModel? efResult = null;
        QuoteDetailsReadModel? dapperResult = null;

        for (var i = 0; i < measuredCalls; i++)
        {
            stopwatch.Restart();
            efResult = await efHandler.Handle(efQuery, CancellationToken.None);
            stopwatch.Stop();
            efElapsed += stopwatch.Elapsed;

            stopwatch.Restart();
            dapperResult = await dapperHandler.Handle(dapperQuery, CancellationToken.None);
            stopwatch.Stop();
            dapperElapsed += stopwatch.Elapsed;
        }

        // Assert: the timings only mean something if both handlers returned the quote.
        efResult.Should().NotBeNull("quote 1 must exist in quotes_benchmark");
        dapperResult.Should().NotBeNull("quote 1 must exist in quotes_benchmark");

        // Output
        _output.WriteLine(
            $"EF Core: total {efElapsed.TotalMilliseconds:F2} ms, " +
            $"average {efElapsed.TotalMilliseconds / measuredCalls:F3} ms per call " +
            $"({measuredCalls} calls after {warmUpCalls} warm-up calls)");
        _output.WriteLine(
            $"Dapper:  total {dapperElapsed.TotalMilliseconds:F2} ms, " +
            $"average {dapperElapsed.TotalMilliseconds / measuredCalls:F3} ms per call " +
            $"({measuredCalls} calls after {warmUpCalls} warm-up calls)");
    }

    // Reads the connection string at test run time. Fails clearly if the variable is missing,
    // so a test that is unskipped without the variable cannot pass silently.
    private static SqlServerQuotesDbContext CreateDbContext()
    {
        var connectionString = Environment.GetEnvironmentVariable(ConnectionStringVariable);

        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException(
                $"Environment variable {ConnectionStringVariable} is not set.");
        }

        var options = new DbContextOptionsBuilder<SqlServerQuotesDbContext>()
            .UseSqlServer(connectionString)
            .Options;

        return new SqlServerQuotesDbContext(options);
    }
}
