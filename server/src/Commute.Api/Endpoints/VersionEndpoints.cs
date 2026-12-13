using System.Reflection;
using System.Runtime.InteropServices;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Commute.Api.Endpoints;

/// <param name="Commit">Git commit the assembly was built from; null when built without git (e.g. in Docker).</param>
public sealed record VersionResponse(string Name, string Version, string? Commit, string Framework);

public static class VersionEndpoints
{
    private static readonly VersionResponse Current = Create();

    public static RouteGroupBuilder MapVersionEndpoints(this RouteGroupBuilder group)
    {
        group.MapGet("/version", Ok<VersionResponse> () => TypedResults.Ok(Current));
        return group;
    }

    private static VersionResponse Create()
    {
        // The SDK writes the informational version as "<version>+<commit>"
        var informationalVersion = typeof(VersionEndpoints).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion;
        var parts = informationalVersion.Split('+', 2);

        return new VersionResponse(
            "commute-api",
            parts[0],
            parts.Length > 1 ? parts[1] : null,
            RuntimeInformation.FrameworkDescription);
    }
}
