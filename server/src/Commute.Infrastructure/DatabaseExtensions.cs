using Commute.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Commute.Infrastructure;

public static class DatabaseExtensions
{
    public const string ConnectionName = "commutedb";

    /// <summary>
    /// Registers <see cref="CommuteDbContext"/> with PostGIS support, plus Aspire's health check, retries and
    /// telemetry. Its <see cref="NpgsqlDataSource"/> is registered too, for bulk loads.
    /// </summary>
    public static TBuilder AddCommuteDatabase<TBuilder>(this TBuilder builder) where TBuilder : IHostApplicationBuilder
    {
        builder.Services.AddSingleton(services =>
        {
            var connectionString = services.GetRequiredService<IConfiguration>().GetConnectionString(ConnectionName)
                ?? throw new InvalidOperationException($"Connection string '{ConnectionName}' is not configured.");

            var dataSource = new NpgsqlDataSourceBuilder(connectionString);
            dataSource.UseLoggerFactory(services.GetRequiredService<ILoggerFactory>());
            dataSource.UseNetTopologySuite();
            return dataSource.Build();
        });

        builder.Services.AddDbContextPool<CommuteDbContext>((services, options) =>
            options.UseNpgsql(services.GetRequiredService<NpgsqlDataSource>(), npgsql => npgsql.UseNetTopologySuite()));

        builder.EnrichNpgsqlDbContext<CommuteDbContext>();

        return builder;
    }

    public static async Task MigrateCommuteDatabaseAsync(
        this IServiceProvider services,
        CancellationToken cancellationToken = default)
    {
        await using var scope = services.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<CommuteDbContext>();
        await dbContext.Database.MigrateAsync(cancellationToken);
    }
}
