using System.Net;
using System.Text;
using Mantarraya.Auth.Api.Controllers.Rag;
using Mantarraya.Auth.Api.Data;
using Mantarraya.Auth.Api.Models.Turnno;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using Mantarraya.Auth.Api.Services;

internal sealed class ApiHttpHarness : IDisposable
{
    private readonly WebApplication app;
    public HttpClient Client { get; }
    public StatusRepository Repository { get; } = new();

    private static readonly byte[] Key = Encoding.UTF8.GetBytes("synthetic-local-test-signing-key-spec005-only-0123456789");
    public static string Token(string? code = "TURNNO", string? id = "9CEDF724-D6FE-F011-832E-0022487BBE5D", string? role = null)
    {
        var claims = new List<Claim>();
        if (code is not null) claims.Add(new("applicationCode", code));
        if (id is not null) claims.Add(new("applicationId", id));
        if (role is not null) claims.Add(new(ClaimTypes.Role, role));
        return new JwtSecurityTokenHandler().WriteToken(new JwtSecurityToken("local-test", "local-test", claims,
            expires: DateTime.UtcNow.AddMinutes(5), signingCredentials: new SigningCredentials(new SymmetricSecurityKey(Key), SecurityAlgorithms.HmacSha256)));
    }
    public ApiHttpHarness(IneOcrService? reader = null, TurnnoEmployeesRepository? employees = null,
        Mantarraya.Auth.Api.Controllers.AuthController? auth = null, Microsoft.Extensions.Configuration.IConfiguration? tokenConfig = null,
        ITurnnoEmployeeBiometricsRepository? biometrics = null)
    {
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseKestrel().UseUrls("http://127.0.0.1:0");
        builder.Services.AddControllers().AddApplicationPart(typeof(RagTurnnoController).Assembly).AddControllersAsServices();
        builder.Services.AddSingleton(_ => new RagTurnnoController(reader!, employees!, null, biometrics ?? Repository, NullLogger<RagTurnnoController>.Instance));
        if (auth is not null) builder.Services.AddSingleton(auth);
        builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(options => options.TokenValidationParameters = new()
        {
            ValidIssuer = tokenConfig?["Jwt:Issuer"] ?? "local-test", ValidAudience = tokenConfig?["Jwt:Audience"] ?? "local-test",
            IssuerSigningKey = new SymmetricSecurityKey(tokenConfig is null ? Key : Encoding.UTF8.GetBytes(tokenConfig["Jwt:Key"]!)),
            ValidateIssuer = true, ValidateAudience = true, ValidateLifetime = true, ValidateIssuerSigningKey = true
        });
        builder.Services.AddAuthorization(RagTurnnoAccessPolicy.Configure);
        builder.Services.AddEndpointsApiExplorer();
        builder.Services.AddSwaggerGen(options =>
        {
            options.SwaggerDoc("RAG-TURNNO", new() { Title = "Local SPEC005", Version = "v1" });
            options.SwaggerDoc("Auth", new() { Title = "Local SPEC005 Auth", Version = "v1" });
            options.DocInclusionPredicate((name, description) => description.GroupName == name);
        });
        app = builder.Build();
        app.UseSwagger();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapControllers();
        app.StartAsync().GetAwaiter().GetResult();
        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
        Client = new HttpClient { BaseAddress = new Uri(address) };
        Client.DefaultRequestHeaders.Authorization = new("Bearer", Token());
    }

    public HttpResponseMessage Post(string? json, string contentType = "application/json") =>
        Client.PostAsync("/api/rag-turnno/employees/biometric-status", new StringContent(json ?? string.Empty, Encoding.UTF8, contentType)).GetAwaiter().GetResult();

    public void Dispose()
    {
        Client.Dispose();
        app.DisposeAsync().AsTask().GetAwaiter().GetResult();
    }

    internal sealed class StatusRepository : ITurnnoEmployeeBiometricsRepository
    {
        public int Reads { get; private set; }
        public string? Status { get; set; }
        public bool Missing { get; set; }
        public bool Fail { get; set; }
        public Task<EmployeeBiometricRecord?> GetStatusAsync(long id, CancellationToken cancellationToken)
        {
            Reads++;
            if (Fail) throw new InvalidOperationException("Synthetic failure");
            return Task.FromResult(Missing ? null : new EmployeeBiometricRecord { EmployeeId = id, EnrollmentStatus = Status });
        }
        public Task<EmployeeBiometricRecord?> GetAsync(long id, CancellationToken token) => throw new Exception("Unexpected enrollment read");
        public Task<EmployeeBiometricRecord> UpsertAsync(long id, string? person, string? group, string status, DateTime? date, CancellationToken token) => throw new Exception("Unexpected write");
        public Task<EmployeeBiometricRecord> UpdateStatusAsync(long id, string status, DateTime? date, CancellationToken token) => throw new Exception("Unexpected write");
    }
}
