using Commute.Api.Endpoints;
using Commute.Infrastructure;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();
builder.AddCommuteDatabase();

var app = builder.Build();

if (app.Configuration.GetValue<bool>("Database:MigrateOnStartup"))
{
    await app.Services.MigrateCommuteDatabaseAsync(app.Lifetime.ApplicationStopping);
}

app.MapDefaultEndpoints();
app.MapGroup("/api")
    .MapVersionEndpoints()
    .MapTransitEndpoints();

app.Run();
