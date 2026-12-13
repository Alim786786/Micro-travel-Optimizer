var builder = DistributedApplication.CreateBuilder(args);

// The docker compose database, so that a GTFS import works for both ways of running the stack. It keeps running
// after the AppHost stops. The API and the worker connect to it by default (appsettings.Development.json).
var database = builder.AddExecutable("database", "docker", "../../..", "compose", "up", "--detach", "--wait", "db");

var api = builder.AddDotnetProject("api", "../Commute.Api/Commute.Api.csproj")
    .WaitForCompletion(database)
    .WithHttpHealthCheck("/health");

builder.AddDotnetProject("worker", "../Commute.Worker/Commute.Worker.csproj")
    .WaitForCompletion(database);

builder.AddJavaScriptApp("web", "../../../web", "dev")
    .WithNpm(install: true)
    .WithReference(api)
    .WithEnvironment("BACKEND_URL", api.GetEndpoint("http"))
    .WithHttpEndpoint(port: 3000, env: "PORT")
    .WithExternalHttpEndpoints();

builder.Build().Run();
