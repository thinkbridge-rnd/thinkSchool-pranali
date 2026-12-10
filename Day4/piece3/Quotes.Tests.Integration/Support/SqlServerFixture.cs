using Testcontainers.MsSql;

namespace Quotes.Tests.Integration.Support;

// Starts one real SQL Server 2022 in Docker before the first test and removes it after the last.
// All test classes share this one container; each test gets its own database inside it.
public sealed class SqlServerFixture : IAsyncLifetime
{
    private readonly MsSqlContainer _container =
        new MsSqlBuilder("mcr.microsoft.com/mssql/server:2022-latest").Build();

    // Points at the container's server. The factory adds a unique database name to it.
    public string ConnectionString => _container.GetConnectionString();

    // The first run downloads the image, so this can take a few minutes.
    public Task InitializeAsync() => _container.StartAsync();

    public Task DisposeAsync() => _container.DisposeAsync().AsTask();
}
