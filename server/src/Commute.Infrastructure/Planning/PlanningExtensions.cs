using Commute.Core.Geocoding;
using Commute.Core.Planning;
using Commute.Infrastructure.Geocoding;
using Commute.Infrastructure.Streets;
using Commute.Infrastructure.Transit;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Commute.Infrastructure.Planning;

public static class PlanningExtensions
{
    internal const string UserAgentProduct = "MicroCommuteOptimizer/0.1";

    /// <summary>
    /// Registers <see cref="TripPlanner"/> with the geocoding and street routing it needs. Needs
    /// <see cref="DatabaseExtensions.AddCommuteDatabase"/>.
    /// </summary>
    public static TBuilder AddPlanning<TBuilder>(this TBuilder builder) where TBuilder : IHostApplicationBuilder
    {
        var services = builder.Services;
        services.TryAddSingleton(TimeProvider.System);
        services.AddMemoryCache();
        services.AddOptions<PlannerOptions>().BindConfiguration(PlannerOptions.SectionName);
        services.AddSingleton(provider => provider.GetRequiredService<IOptions<PlannerOptions>>().Value);

        services.AddOptions<NominatimOptions>().BindConfiguration(NominatimOptions.SectionName);
        services.AddSingleton(provider => new RequestPacer(
            provider.GetRequiredService<TimeProvider>(), provider.GetRequiredService<IOptions<NominatimOptions>>().Value.MinInterval));
        services.AddTransient<PacingHandler>();
        services.AddHttpClient(NominatimGeocoder.HttpClientName, (provider, client) =>
            {
                var options = provider.GetRequiredService<IOptions<NominatimOptions>>().Value;
                client.BaseAddress = new Uri(options.BaseUrl);
                client.Timeout = options.Timeout;
                client.DefaultRequestHeaders.UserAgent.ParseAdd($"{UserAgentProduct} (+{options.Contact})");
                client.DefaultRequestHeaders.AcceptLanguage.ParseAdd("en");
            })
            // Handlers added here are inside the ones that ServiceDefaults adds to every client, such as retries
            .AddHttpMessageHandler<PacingHandler>();
        services.AddSingleton<NominatimGeocoder>();
        services.AddSingleton<IGeocoder, CachedGeocoder>();
        services.AddSingleton<PlaceLocator>();

        services.AddOptions<OpenRouteServiceOptions>().BindConfiguration(OpenRouteServiceOptions.SectionName)
            .Configure<IConfiguration>((options, configuration) => options.ApiKey ??= configuration["ORS_API_KEY"]);
        services.AddHttpClient(OpenRouteServiceRouter.HttpClientName, (provider, client) =>
            {
                var options = provider.GetRequiredService<IOptions<OpenRouteServiceOptions>>().Value;
                client.BaseAddress = new Uri(options.BaseUrl);
                client.Timeout = options.Timeout;
            })
            .RedactLoggedHeaders(["Authorization"]);
        services.AddSingleton(provider => new StraightLineStreetRouter(provider.GetRequiredService<PlannerOptions>().Driving));
        services.AddSingleton<IStreetRouter, OpenRouteServiceRouter>();

        services.AddSingleton<IShapeSource, ShapeSource>();
        services.AddSingleton<TripPlanner>();
        return builder;
    }
}
