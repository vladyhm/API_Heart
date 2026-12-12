using Mantarraya.Auth.Api.Data;
using Mantarraya.Auth.Api.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;

// Diagnóstico opt-in: carga la misma configuración y proveedor de secretos.
// Nunca abre conexiones SQL, ejecuta SP ni imprime cadenas/credenciales.
internal static class ApiConnectionTargets
{
    internal static async Task<int> RunAsync(string apiRoot, string environment)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            ContentRootPath = Path.GetFullPath(apiRoot), EnvironmentName = environment,
            ApplicationName = typeof(AuthRepository).Assembly.GetName().Name
        });
        Console.WriteLine($"ConfigurationEnvironment={environment}; SQL environment requires separate confirmation.");
        var auth = PrintTarget("AUTH_DEFAULT_CONNECTION", builder.Configuration.GetConnectionString("DefaultConnection"));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        try
        {
            var provider = new AzureKeyVaultSecretProvider(builder.Configuration);
            var turnno = await provider.GetSecretAsync("sql-default-connection", timeout.Token);
            return PrintTarget("TURNNO_KEYVAULT_CONNECTION", turnno) && auth ? 0 : 2;
        }
        catch (Exception exception)
        {
            Console.WriteLine($"TURNNO_KEYVAULT_CONNECTION: unavailable; errorType={exception.GetType().Name}; details suppressed.");
            return 2;
        }
    }
    private static bool PrintTarget(string label, string? connection)
    {
        if (string.IsNullOrWhiteSpace(connection))
        {
            Console.WriteLine($"{label}: unavailable.");
            return false;
        }
        try
        {
            var parsed = new SqlConnectionStringBuilder(connection);
            Console.WriteLine($"{label}: server={parsed.DataSource}; database={parsed.InitialCatalog}; identityMatchesDeclaredUser={parsed.UserID.Equals("sqladmin", StringComparison.OrdinalIgnoreCase)}.");
            return !string.IsNullOrWhiteSpace(parsed.DataSource) && !string.IsNullOrWhiteSpace(parsed.InitialCatalog);
        }
        catch (Exception)
        {
            Console.WriteLine($"{label}: invalid connection configuration; details suppressed.");
            return false;
        }
    }
}
