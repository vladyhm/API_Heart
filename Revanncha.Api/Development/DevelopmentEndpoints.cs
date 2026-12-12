namespace Revanncha.Api.Development;

public static class DevelopmentEndpoints
{
    public static void MapDevelopmentEndpoints(this WebApplication app)
    {
        app.MapGet("/api/dev/connection-test", () =>
            Results.Ok(new ConnectionTestResponse(true, "REVANNCHA", DateTimeOffset.UtcNow)));
    }

    private sealed record ConnectionTestResponse(
        bool Success, string Application, DateTimeOffset ServerTime);
}
