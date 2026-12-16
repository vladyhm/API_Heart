using System.Text;
using Mantarraya.Auth.Api;
using Mantarraya.Auth.Api.Data;
using Mantarraya.Auth.Api.Models.Vision;
using Mantarraya.Auth.Api.Models.RagMarVirtual;
using Mantarraya.Auth.Api.Services;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.OpenApi.Models;
using Microsoft.IdentityModel.Tokens;
using Swashbuckle.AspNetCore.SwaggerGen;

var builder = WebApplication.CreateBuilder(args);
const string ContactCorsPolicy = "ContactFormCors";

// Add services to the container.

builder.Services.AddControllers().ConfigureApiBehaviorOptions(options =>
{
    var fallback=options.InvalidModelStateResponseFactory;
    options.InvalidModelStateResponseFactory=context=>context.HttpContext.Request.Path.StartsWithSegments(KioskDeviceProofValidator.Root,StringComparison.OrdinalIgnoreCase)
        ? new Microsoft.AspNetCore.Mvc.BadRequestObjectResult(new Mantarraya.Auth.Api.Models.Turnno.KioskDeviceApiError("INPUT","INVALID_REQUEST"))
        : context.HttpContext.Request.Path.StartsWithSegments("/api/hineba/catalogo", StringComparison.OrdinalIgnoreCase)
            ? new Microsoft.AspNetCore.Mvc.BadRequestObjectResult(new Mantarraya.Auth.Api.Models.HinebaCatalog.CatalogApiError("INVALID_REQUEST", "Los datos de la solicitud no son válidos."))
            : context.HttpContext.Request.Path.StartsWithSegments("/api/rutto/catalogos", StringComparison.OrdinalIgnoreCase)
                ? new Microsoft.AspNetCore.Mvc.BadRequestObjectResult(new Mantarraya.Auth.Api.Models.RuttoCatalog.CatalogError("INVALID_REQUEST", "Los datos de la solicitud no son válidos."))
                : fallback(context);
});
var allowedCorsOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? Array.Empty<string>();
builder.Services.AddCors(options =>
{
    options.AddPolicy(ContactCorsPolicy, policy =>
    {
        if (allowedCorsOrigins.Length > 0)
        {
            policy.WithOrigins(allowedCorsOrigins);
        }

        policy
            .WithMethods("GET", "POST", "OPTIONS")
            .WithHeaders("Authorization", "Content-Type");
    });
});
// Learn more about configuring Swagger/OpenAPI at https://aka.ms/aspnetcore/swashbuckle
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(options =>
{
    options.SwaggerDoc("Auth", new OpenApiInfo { Title = "Auth", Version = "v1" });
    options.SwaggerDoc("Logs", new OpenApiInfo { Title = "Logs", Version = "v1" });
    options.SwaggerDoc("RAG-Refacciones", new OpenApiInfo { Title = "RAG-Refacciones", Version = "v1" });
    options.SwaggerDoc("RAG-TURNNO", new OpenApiInfo { Title = "RAG-TURNNO", Version = "v1" });
    options.SwaggerDoc("Notifications", new OpenApiInfo { Title = "Notifications", Version = "v1" });
    options.SwaggerDoc("RAG-INVENTORY", new OpenApiInfo { Title = "RAG-INVENTORY", Version = "v1" });
    options.SwaggerDoc("RAG-ZonaAzul", new OpenApiInfo { Title = "RAG-ZonaAzul", Version = "v1" });
    options.SwaggerDoc("RAG-MarVirtual", new OpenApiInfo { Title = "RAG-MarVirtual", Version = "v1" });
    options.SwaggerDoc("RAG-RUTTO", new OpenApiInfo { Title = "RAG-RUTTO", Version = "v1" });
    options.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
    {
        Name = "Authorization",
        Type = SecuritySchemeType.Http,
        Scheme = "bearer",
        BearerFormat = "JWT",
        In = ParameterLocation.Header,
        Description = "JWT en el encabezado Authorization: Bearer {token}."
    });
    options.OperationFilter<LivenessBearerSecurityOperationFilter>();
    options.OperationFilter<HinebaCatalogBearerSecurityOperationFilter>();
    options.OperationFilter<RuttoCatalogBearerSecurityOperationFilter>();
    options.OperationFilter<HinebaInventoryAdjustmentOperationFilter>();
    options.SchemaFilter<HinebaCatalogRequestSchemaFilter>();

    options.DocInclusionPredicate((docName, apiDesc) =>
    {
        var groupName = apiDesc.GroupName;
        if (string.IsNullOrWhiteSpace(groupName))
        {
            return false;
        }

        return string.Equals(groupName, docName, StringComparison.OrdinalIgnoreCase);
    });
});

// Repositorio y servicios
builder.Services.Configure<AzureOpenAIOptions>(builder.Configuration.GetSection("AzureOpenAI"));
builder.Services.Configure<RagChatFoundryOptions>(builder.Configuration.GetSection(RagChatFoundryOptions.SectionName));
builder.Services.AddScoped<RagMarVirtualRepository>();
builder.Services.AddScoped<ApplicationRegistrationRepository>();
builder.Services.AddScoped<ScreenRegistrationRepository>();
builder.Services.AddScoped<RoleRegistrationRepository>();
builder.Services.AddScoped<UserRegistrationRepository>();
builder.Services.AddScoped<CompanyApplicationLinkRepository>();
builder.Services.AddScoped<RoleScreenLinkRepository>();
builder.Services.AddHttpContextAccessor();
builder.Services.AddSingleton<Azure.Core.TokenCredential>(_ => FoundryRagChatIntentClassifier.CreateApplicationCredential());
builder.Services.AddHttpClient<IRagChatIntentClassifier, FoundryRagChatIntentClassifier>((serviceProvider, client) =>
{
    var options = serviceProvider.GetRequiredService<Microsoft.Extensions.Options.IOptions<RagChatFoundryOptions>>().Value;
    client.Timeout = TimeSpan.FromSeconds(Math.Clamp(options.AgentTimeoutSeconds, 1, 120));
}).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
builder.Services.AddScoped<AuthRepository>();
builder.Services.AddScoped<RuttoCatalogRepository>();
builder.Services.AddHttpClient<IGoogleIdTokenValidator, GoogleIdTokenValidator>();
builder.Services.AddScoped<ErrorLogsRepository>();
builder.Services.AddScoped<IZonaAzulRepository, ZonaAzulRepository>();
builder.Services.AddScoped<NotificationsRepository>();
builder.Services.AddScoped<IHinebaCatalogRepository, HinebaCatalogRepository>();
builder.Services.AddScoped<IHinebaInventoryMobileService, HinebaInventoryMobileService>();
builder.Services.AddScoped<PasswordHasher>();
builder.Services.AddScoped<UserUrlConfirmationCipher>();
builder.Services.AddScoped<PartsRepository>();
builder.Services.AddScoped<RagCartRepository>();
builder.Services.AddScoped<RagPartsRepository>();
builder.Services.AddScoped<RagInventoryRepository>();
builder.Services.AddScoped<IRagAlphaInventoryRepository, RagAlphaInventoryRepository>();
builder.Services.AddScoped<TurnnoEmployeesRepository>();
builder.Services.AddScoped<TurnnoEmployeeBiometricsRepository>();
builder.Services.AddScoped<ITurnnoEmployeeBiometricsRepository>(sp => sp.GetRequiredService<TurnnoEmployeeBiometricsRepository>());
builder.Services.AddScoped<TurnnoEmployeeAttendanceRepository>();
builder.Services.AddScoped<ITurnnoEmployeeAttendanceRepository>(sp => sp.GetRequiredService<TurnnoEmployeeAttendanceRepository>());
builder.Services.AddScoped<AzureSearchService>();
builder.Services.AddScoped<AzureBlobStorageService>();
builder.Services.AddScoped<AcsEmailService>();
builder.Services.AddSingleton<ISecretProvider, AzureKeyVaultSecretProvider>();
builder.Services.AddScoped<DocumentIntelligenceService>();
builder.Services.AddScoped<IneOcrParser>();
builder.Services.AddScoped<IneOcrService>();
builder.Services.AddScoped<FaceEnrollmentService>();
builder.Services.AddScoped<AzureFaceIdentificationService>();
builder.Services.AddScoped<AzureFaceLivenessService>();
// El repositorio es sin estado: obtiene una conexión SQL nueva por operación y
// depende únicamente del proveedor de secretos singleton. Así el validador
// singleton conserva la ventana de nonce de un solo uso sin capturar un scope.
builder.Services.AddSingleton<TurnnoKioskDeviceRepository>();
builder.Services.AddSingleton<ITurnnoKioskDeviceRepository>(sp => sp.GetRequiredService<TurnnoKioskDeviceRepository>());
builder.Services.AddSingleton<TurnnoDeviceRequestSignatureValidator>();
builder.Services.AddSingleton<TimeProvider>(TimeProvider.System);
builder.Services.AddSingleton<KioskDeviceProofValidator>();
builder.Services.AddSingleton<KioskDeviceRequestLimits>();
builder.Services.AddSingleton<Microsoft.AspNetCore.Authorization.IAuthorizationMiddlewareResultHandler, KioskDeviceAuthorizationResultHandler>();
builder.Services.AddScoped<IKioskDeviceProtectionRepository, KioskDeviceProtectionRepository>();
builder.Services.AddScoped<IKioskDeviceAuthorizationRepository, KioskDeviceAuthorizationRepository>();
builder.Services.AddScoped<IKioskDeviceRegistrationRepository, KioskDeviceRegistrationRepository>();
builder.Services.AddScoped<IKioskAdministrationAccess,KioskAdministrationRepository>();
builder.Services.AddScoped<IKioskDeviceAdministrationRepository,KioskDeviceAdministrationRepository>();
builder.Services.AddSingleton<FaceAccessAttemptCoordinator>();
builder.Services.AddSingleton<FaceDetectionTelemetry>();
builder.Services.AddHttpClient();
// Solo identificación: no permitir logs automáticos de URI con personId/grupo.
builder.Services.AddHttpClient("TurnnoFaceIdentification").RemoveAllLoggers();
builder.Services.AddHttpClient("TurnnoFaceLiveness").RemoveAllLoggers();
builder.Services.AddHttpClient<IVisionService, VisionService>((serviceProvider, client) =>
{
    var options = serviceProvider
        .GetRequiredService<Microsoft.Extensions.Options.IOptions<AzureOpenAIOptions>>()
        .Value;

    if (!string.IsNullOrWhiteSpace(options.Endpoint))
    {
        client.BaseAddress = new Uri(options.Endpoint.TrimEnd('/') + "/");
    }
});
builder.Services.AddHttpClient<FirebasePushNotificationService>();
builder.Services.AddScoped<FirebasePushNotificationService>();
builder.Services.AddScoped<IKioskDeviceNotificationRepository,KioskDeviceNotificationRepository>();
builder.Services.AddScoped<IKioskNotificationRecipientsRepository,KioskNotificationRecipientsRepository>();
builder.Services.AddScoped<IKioskNotificationTransport,KioskFirebaseTransport>();
builder.Services.AddScoped<KioskNotificationProcessor>();
builder.Services.AddHostedService<KioskDeviceNotificationWorker>();
builder.Services.AddScoped<NotificationsDispatchService>();
builder.Services.AddSingleton<EmailBackgroundQueue>();
builder.Services.AddSingleton<IEmailQueue>(sp => sp.GetRequiredService<EmailBackgroundQueue>());
builder.Services.AddHostedService(sp => sp.GetRequiredService<EmailBackgroundQueue>());

// JWT
var jwtSection = builder.Configuration.GetSection("Jwt");
var jwtSigningKey = jwtSection["Key"];
if (string.IsNullOrWhiteSpace(jwtSigningKey))
{
    throw new InvalidOperationException(
        "Missing required Jwt:Key configuration. Set it through .NET User Secrets for Development or protected deployment configuration.");
}

var keyBytes = Encoding.UTF8.GetBytes(jwtSigningKey);
if (keyBytes.Length < 32)
{
    throw new InvalidOperationException("Jwt:Key must contain at least 32 UTF-8 bytes.");
}

builder.Services
    .AddAuthentication(options =>
    {
        options.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
        options.DefaultChallengeScheme = JwtBearerDefaults.AuthenticationScheme;
    })
    .AddJwtBearer(options =>
    {
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidIssuer = jwtSection["Issuer"],
            ValidAudience = jwtSection["Audience"],
            IssuerSigningKey = new SymmetricSecurityKey(keyBytes),
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true
        };
    });

builder.Services.AddAuthorization(options =>
{
    RagTurnnoAccessPolicy.Configure(options);
    RagAlphaInventoryAccessPolicy.Configure(options);
    RagMarVirtualAccessPolicy.Configure(options);
    options.AddPolicy(Mantarraya.Auth.Api.Models.RuttoCatalog.CatalogScope.Policy, policy => policy
        .AddAuthenticationSchemes(JwtBearerDefaults.AuthenticationScheme)
        .RequireAuthenticatedUser()
        .RequireAssertion(context => Mantarraya.Auth.Api.Models.RuttoCatalog.CatalogScope.FromClaims(context.User) is not null));
    // Any endpoint that only declares [Authorize] is unavailable to a guest.
    options.DefaultPolicy = new Microsoft.AspNetCore.Authorization.AuthorizationPolicyBuilder()
        .RequireAuthenticatedUser()
        .RequireAssertion(context => !context.User.IsInRole("GUEST"))
        .Build();

    // A guest is intentionally limited to part-search endpoints. Authenticated
    // non-guest users retain access to those endpoints as well.
    options.AddPolicy("PartSearch", policy => policy.RequireAuthenticatedUser());
});

var app = builder.Build();

// Habilitar Swagger SIEMPRE.
app.UseSwagger();
app.UseSwaggerUI(options =>
{
    options.SwaggerEndpoint("/swagger/Auth/swagger.json", "Auth");
    options.SwaggerEndpoint("/swagger/Logs/swagger.json", "Logs");
    options.SwaggerEndpoint("/swagger/RAG-Refacciones/swagger.json", "RAG-Refacciones");
    options.SwaggerEndpoint("/swagger/RAG-TURNNO/swagger.json", "RAG-TURNNO");
    options.SwaggerEndpoint("/swagger/Notifications/swagger.json", "Notifications");
    options.SwaggerEndpoint("/swagger/RAG-INVENTORY/swagger.json", "RAG-INVENTORY");
    options.SwaggerEndpoint("/swagger/RAG-ZonaAzul/swagger.json", "RAG-ZonaAzul");
    options.SwaggerEndpoint("/swagger/RAG-MarVirtual/swagger.json", "RAG-MarVirtual");
    options.SwaggerEndpoint("/swagger/RAG-RUTTO/swagger.json", "RAG-RUTTO");
});

app.UseHttpsRedirection();
app.UseCors(ContactCorsPolicy);
// Medición solo SPEC 006; precede autenticación/model binding y no captura cuerpos.
app.UseMiddleware<FaceDetectionTimingMiddleware>();
app.UseAuthentication();
// SPEC012: límites antes de binding/crypto; RemoteIpAddress no se toma de forwarded ajenos.
app.UseMiddleware<KioskDeviceRequestLimitsMiddleware>();
app.UseAuthorization();
app.MapControllers();
app.Run();

public sealed class LivenessBearerSecurityOperationFilter : IOperationFilter
{
    private static readonly HashSet<string> LivenessActions =
    ["CreateLivenessSession", "CompleteLiveness", "CancelLiveness"];

    public void Apply(OpenApiOperation operation, OperationFilterContext context)
    {
        var action = context.ApiDescription.ActionDescriptor as ControllerActionDescriptor;
        if (action is null || !LivenessActions.Contains(action.ActionName))
        {
            return;
        }

        operation.Security ??= new List<OpenApiSecurityRequirement>();
        operation.Security.Add(new OpenApiSecurityRequirement
        {
            [new OpenApiSecurityScheme
            {
                Reference = new OpenApiReference
                {
                    Type = ReferenceType.SecurityScheme,
                    Id = "Bearer"
                }
            }] = Array.Empty<string>()
        });
    }
}
