using Testcontainers.PostgreSql;

namespace Commute.Tests;

/// <summary>A throwaway PostGIS container, shared by the tests in one class. Requires Docker.</summary>
public sealed class PostgisFixture : IAsyncLifetime
{
    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder("postgis/postgis:17-3.5").Build();

    public string ConnectionString => _container.GetConnectionString();

    public async ValueTask InitializeAsync() => await _container.StartAsync();

    public ValueTask DisposeAsync() => _container.DisposeAsync();
}
