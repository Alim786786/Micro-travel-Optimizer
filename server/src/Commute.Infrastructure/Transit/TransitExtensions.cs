using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

namespace Commute.Infrastructure.Transit;

public sealed class TransitOptions
{
    public const string SectionName = "Transit";

    /// <summary>How often to check whether an import has activated another feed.</summary>
    public TimeSpan FeedCheckInterval { get; set; } = TimeSpan.FromSeconds(30);
}

public static class TransitExtensions
{
    /// <summary>
    /// Keeps the active feed's timetable in memory, available from <see cref="TimetableProvider"/>. Needs
    /// <see cref="DatabaseExtensions.AddCommuteDatabase"/>.
    /// </summary>
    public static TBuilder AddTransitRouting<TBuilder>(this TBuilder builder) where TBuilder : IHostApplicationBuilder
    {
        builder.Services.AddOptions<TransitOptions>().BindConfiguration(TransitOptions.SectionName);
        builder.Services.TryAddSingleton(TimeProvider.System);
        builder.Services.AddSingleton<TimetableLoader>();
        builder.Services.AddSingleton<TimetableProvider>();
        builder.Services.AddHostedService<TimetableRefreshService>();
        return builder;
    }
}
