using Commute.Api.Endpoints;
using Commute.Infrastructure;
using Commute.Infrastructure.Planning;
using Commute.Infrastructure.Realtime;
using Commute.Infrastructure.Transit;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();
builder.AddCommuteDatabase();
builder.AddTransitRouting();
builder.AddLiveTimes();
builder.AddPlanning();

var app = builder.Build();

if (app.Configuration.GetValue<bool>("Database:MigrateOnStartup"))
{
    await app.Services.MigrateCommuteDatabaseAsync(app.Lifetime.ApplicationStopping);
}

app.MapDefaultEndpoints();
app.MapGroup("/api")
    .MapVersionEndpoints()
    .MapTransitEndpoints()
    .MapTransitRouteEndpoints()
    .MapRealtimeEndpoints()
    .MapPlanEndpoints();

app.Run();
