using Microsoft.AspNetCore.Http;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using QuotesApi.Data;
using QuotesApi.Middleware;
using QuotesApi.Models;
using QuotesApi.Repositories;
using Xunit;

namespace QuotesApi.Tests;

// Checks the fixes carried over from Day 1 Piece 3.
public class QuoteListAndErrorTests
{
    [Fact]
    public async Task CountAsyncReturnsAllQuotesWhilePagingReturnsOnePage()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<QuotesDbContext>()
            .UseSqlite(connection)
            .Options;
        await using var db = new QuotesDbContext(options);
        await db.Database.EnsureCreatedAsync();
        await db.Quotes.AddRangeAsync(
            new Quote { Author = "Author One", Text = "First quote" },
            new Quote { Author = "Author Two", Text = "Second quote" },
            new Quote { Author = "Author Three", Text = "Third quote" });
        await db.SaveChangesAsync();
        var repository = new QuoteRepository(db, NullLogger<QuoteRepository>.Instance);

        var page = await repository.GetQuotesAsync(2, 2, CancellationToken.None);
        var totalCount = await repository.CountAsync(CancellationToken.None);

        Assert.Single(page);
        Assert.Equal(3, totalCount);
    }

    [Fact]
    public async Task BadRequestExceptionBecomes400InsteadOf500()
    {
        var middleware = new ExceptionMiddleware(
            _ => throw new BadHttpRequestException("Failed to read the request body."),
            NullLogger<ExceptionMiddleware>.Instance);
        var context = new DefaultHttpContext();
        context.Response.Body = new MemoryStream();

        await middleware.InvokeAsync(context);

        Assert.Equal(StatusCodes.Status400BadRequest, context.Response.StatusCode);
        Assert.Equal("application/problem+json", context.Response.ContentType);
    }

    [Fact]
    public async Task UnexpectedExceptionStillBecomes500()
    {
        var middleware = new ExceptionMiddleware(
            _ => throw new InvalidOperationException("Something broke."),
            NullLogger<ExceptionMiddleware>.Instance);
        var context = new DefaultHttpContext();
        context.Response.Body = new MemoryStream();

        await middleware.InvokeAsync(context);

        Assert.Equal(StatusCodes.Status500InternalServerError, context.Response.StatusCode);
    }
}
