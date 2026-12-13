var builder = DistributedApplication.CreateBuilder(args);

// The image must be set before WithDataVolume, which picks the data directory from the tag.
var postgres = builder.AddPostgres("postgres")
    .WithImage("postgis/postgis", "17-3.5")
    .WithDataVolume("commute-aspire-pgdata");

var database = postgres.AddDatabase("commutedb");

var api = builder.AddDotnetProject("api", "../Commute.Api/Commute.Api.csproj")
    .WithReference(database)
    .WaitFor(database)
    .WithHttpHealthCheck("/health");

builder.AddDotnetProject("worker", "../Commute.Worker/Commute.Worker.csproj")
    .WithReference(database)
    .WaitFor(database);

builder.AddJavaScriptApp("web", "../../../web", "dev")
    .WithNpm(install: true)
    .WithReference(api)
    .WithHttpEndpoint(port: 3000, env: "PORT")
    .WithExternalHttpEndpoints();

builder.Build().Run();
