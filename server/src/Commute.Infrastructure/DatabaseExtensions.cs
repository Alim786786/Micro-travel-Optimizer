using Commute.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Commute.Infrastructure;

public static class DatabaseExtensions
{
    public const string ConnectionName = "commutedb";

    /// <summary>
    /// Registers <see cref="CommuteDbContext"/> with PostGIS support, plus Aspire's health check, retries and telemetry.
    /// </summary>
    public static TBuilder AddCommuteDatabase<TBuilder>(this TBuilder builder) where TBuilder : IHostApplicationBuilder
    {
        builder.Services.AddDbContextPool<CommuteDbContext>((services, options) =>
        {
            var connectionString = services.GetRequiredService<IConfiguration>().GetConnectionString(ConnectionName)
                ?? throw new InvalidOperationException($"Connection string '{ConnectionName}' is not configured.");

            options.UseNpgsql(connectionString, npgsql => npgsql.UseNetTopologySuite());
        });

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
