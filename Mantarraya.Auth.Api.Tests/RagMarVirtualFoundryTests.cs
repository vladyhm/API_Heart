using Azure;
using Azure.Core;
using System.Net;
using System.Text;
using System.Text.Json;
using Mantarraya.Auth.Api.Models.RagMarVirtual;
using Mantarraya.Auth.Api.Services;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.DependencyInjection;

internal static class RagMarVirtualFoundryTests
{
    public static IEnumerable<(string Name, Action Test)> All =>
    [
        ("SPEC006 Q020 identity diagnostic exposes only allowlisted code in authorized context", IdentityDiagnostic),
        ("SPEC006 Q020 typed client DI resolves and invokes with registered application credential", TypedClientResolution),
        ("SPEC006 Q020 malformed outer response shapes fail closed", InvalidShapes),
        ("SPEC006 Q020 static context preserves literal query filters for the single agent call", AgentContext),
        ("SPEC006 T078 typo correction is a single v5 mock call that preserves the synthetic search term and filter", T078UserTypoCorrectionContract),
        ("SPEC006 Q020 invocation counter requires authorized chat context marker", DevelopmentCounter),
        ("SPEC006 Q020 identity unavailable makes zero provider calls", IdentityFailure),
        ("SPEC005 Q020 Responses Entra pins agent v5 without model key", () => Valid("reintentar", "Qué roles tiene qa@example.test", "Voy a revisar los roles.")),
        ("SPEC006 Q020 clarification preserves agent text", () => Valid("aclarar", null, "¿Qué usuario quieres consultar?")),
        ("SPEC006 Q020 out of scope preserves agent text", () => Valid("fuera_de_alcance", null, "Puedo ayudarte con consultas de accesos.")),
        ("SPEC006 Q020 rejects unknown action", () => Invalid(new { accion="ejecutar_sql", consultaReformulada="Dame usuarios", mensajeAlUsuario="Revisaré." })),
        ("SPEC006 Q020 rejects empty retry", () => Invalid(new { accion="reintentar", consultaReformulada="", mensajeAlUsuario="Revisaré." })),
        ("SPEC006 Q020 rejects missing message", () => Invalid(new { accion="aclarar", consultaReformulada=(string?)null })),
        ("SPEC006 Q020 rejects markup message", () => Invalid(new { accion="aclarar", consultaReformulada=(string?)null, mensajeAlUsuario="<script>x</script>" })),
        ("SPEC006 Q020 rejects oversized message", () => Invalid(new { accion="aclarar", consultaReformulada=(string?)null, mensajeAlUsuario=new string('a',2001) })),
        ("SPEC006 Q020 rejects direct-model old schema", () => Invalid(new { intent="query",relationCode="ROLE_USER",directionCode="RIGHT_TO_LEFT" })),
        ("SPEC006 Q020 rejects duplicate contract property", () => Rejects("{\"accion\":\"aclarar\",\"accion\":\"reintentar\",\"consultaReformulada\":null,\"mensajeAlUsuario\":\"Pregunta\"}")),
        ("SPEC005 Q020 rate limit controlled with one call", () => Failure((HttpStatusCode)429, "FOUNDRY_RATE_LIMITED")),
        ("SPEC006 Q020 forbidden controlled with one call", () => Failure(HttpStatusCode.Forbidden, "FOUNDRY_REQUEST_REJECTED")),
        ("SPEC006 Q020 server failure controlled with one call", () => Failure(HttpStatusCode.ServiceUnavailable, "FOUNDRY_UNAVAILABLE"))
    ];
    private static void IdentityDiagnostic()
    {
        const string secret="SYNTHETIC_SECRET_MUST_NOT_APPEAR";
        foreach(var authorized in new[]{true,false})
        foreach(var scenario in new[]{"inner-aadsts","unknown","unavailable"})
        {
            var context=new Microsoft.AspNetCore.Http.DefaultHttpContext();
            if(authorized) context.Items[FoundryRagChatIntentClassifier.AuthorizedCounterKey]=0;
            var accessor=new Microsoft.AspNetCore.Http.HttpContextAccessor{HttpContext=context};
            Exception error=scenario switch
            {
                "inner-aadsts"=>new Azure.Identity.AuthenticationFailedException(secret,new AggregateException(new InvalidOperationException("AADSTS7000215: "+secret+" token=synthetic-token tenant=synthetic-tenant"))),
                "unavailable"=>new Azure.Identity.CredentialUnavailableException(secret),
                _=>new Azure.Identity.AuthenticationFailedException(secret)
            };
            string expected=scenario switch {"inner-aadsts"=>"AADSTS7000215", "unavailable"=>"CREDENTIAL_UNAVAILABLE", _=>"AUTHENTICATION_FAILED"};
            var handler=new Handler(HttpStatusCode.OK,"{}"); using var client=new HttpClient(handler);
            var classifier=new FoundryRagChatIntentClassifier(client,Options.Create(new RagChatFoundryOptions()),new FailingCredential(error),accessor);
            try { classifier.ClassifyAsync("consulta",CancellationToken.None).GetAwaiter().GetResult(); throw new Exception("Invalid identity accepted."); }
            catch(RagChatProviderException e) when(e.Code=="FOUNDRY_IDENTITY_UNAVAILABLE")
            {
                if(e.Message.Contains(secret,StringComparison.Ordinal) || handler.Calls!=0) throw new Exception("Identity failed unsafely.");
                if(authorized ? context.Response.Headers["X-Faro-Identity-Error"]!=expected : context.Response.Headers.ContainsKey("X-Faro-Identity-Error")) throw new Exception("Diagnostic scope/code changed.");
                if(context.Response.Headers.Any(h=>h.Value.ToString().Contains(secret,StringComparison.Ordinal))) throw new Exception("Diagnostic leaked identity details.");
            }
        }
    }
    private sealed class FailingCredential(Exception error) : TokenCredential
    {
        public override AccessToken GetToken(TokenRequestContext context,CancellationToken ct)=>throw error;
        public override ValueTask<AccessToken> GetTokenAsync(TokenRequestContext context,CancellationToken ct)=>throw error;
    }
    private static void TypedClientResolution()
    {
        // Reproduce la misma ruta ActivatorUtilities/typed HttpClient usada por el host.
        // Dos constructores compatibles producen HTTP500 incluso sin invocar Foundry.
        var handler=new Handler(HttpStatusCode.OK,JsonSerializer.Serialize(new{output_text=JsonSerializer.Serialize(new{accion="aclarar",consultaReformulada=(string?)null,mensajeAlUsuario="¿Qué usuario?"})}));
        var services=new ServiceCollection();
        services.AddLogging(); services.AddOptions(); services.AddHttpContextAccessor();
        services.AddSingleton<TokenCredential>(Credential());
        services.AddSingleton<Microsoft.Extensions.Hosting.IHostEnvironment>(new TestEnvironment{EnvironmentName="Development"});
        services.AddHttpClient<IRagChatIntentClassifier,FoundryRagChatIntentClassifier>().ConfigurePrimaryHttpMessageHandler(()=>handler);
        using var provider=services.BuildServiceProvider(new ServiceProviderOptions{ValidateOnBuild=true,ValidateScopes=true});
        var classifier=provider.GetRequiredService<IRagChatIntentClassifier>();
        if(!classifier.IsConfigured) throw new Exception("Typed client was not configured.");
        var result=classifier.ClassifyAsync("consulta",CancellationToken.None).GetAwaiter().GetResult();
        if(result.Accion!="aclarar" || handler.Calls!=1) throw new Exception("Typed client did not use injected application credential.");
        // Solo construye la cadena runtime; no adquiere token ni depende de una sesión personal.
        if(FoundryRagChatIntentClassifier.CreateApplicationCredential() is null) throw new Exception("Application credential chain unavailable.");
    }
    private static void InvalidShapes()
    {
        foreach(var body in new[] { "null", "[]", "{\"status\":{}}", "{\"output\":[{\"type\":\"message\",\"content\":{}}]}", "{\"output\":[{\"type\":\"function_call\"}]}" })
        {
            var handler=new Handler(HttpStatusCode.OK,body); using var client=new HttpClient(handler);
            try { Create(client).ClassifyAsync("consulta",CancellationToken.None).GetAwaiter().GetResult(); throw new Exception("Malformed shape accepted."); }
            catch(JsonException) { if(handler.Calls!=1) throw new Exception("Unexpected retry."); }
        }
    }
    private static void DevelopmentCounter()
    {
        foreach(var authorized in new[]{true,false})
        {
            var context=new Microsoft.AspNetCore.Http.DefaultHttpContext();
            var accessor=new Microsoft.AspNetCore.Http.HttpContextAccessor{HttpContext=context};
            if(authorized) context.Items[FoundryRagChatIntentClassifier.AuthorizedCounterKey]=0;
            var handler=new Handler(HttpStatusCode.OK,JsonSerializer.Serialize(new{output_text=JsonSerializer.Serialize(new{accion="aclarar",consultaReformulada=(string?)null,mensajeAlUsuario="¿Qué usuario?"})}));
            using var client=new HttpClient(handler);
            var provider=new FoundryRagChatIntentClassifier(client,Options.Create(new RagChatFoundryOptions()),Credential(),accessor);
            provider.ClassifyAsync("consulta",CancellationToken.None).GetAwaiter().GetResult();
            if(authorized ? context.Response.Headers["X-Faro-Agent-Calls"]!="1" || (int)context.Items[FoundryRagChatIntentClassifier.AuthorizedCounterKey]! != 1 : context.Response.Headers.ContainsKey("X-Faro-Agent-Calls")) throw new Exception("Wrong diagnostic exposure.");
        }
    }
    private static void IdentityFailure()
    {
        var handler=new Handler(HttpStatusCode.OK,"{}"); using var client=new HttpClient(handler);
        var provider=new FoundryRagChatIntentClassifier(client,Options.Create(new RagChatFoundryOptions()),new UnavailableCredential());
        try { provider.ClassifyAsync("consulta",CancellationToken.None).GetAwaiter().GetResult(); throw new Exception("Missing identity accepted."); }
        catch(RagChatProviderException e) when(e.Code=="FOUNDRY_IDENTITY_UNAVAILABLE") { if(handler.Calls!=0) throw new Exception("Provider invoked without identity."); }
    }
    private sealed class UnavailableCredential : TokenCredential
    {
        public override AccessToken GetToken(TokenRequestContext context,CancellationToken ct)=>throw new Azure.Identity.CredentialUnavailableException("synthetic");
        public override ValueTask<AccessToken> GetTokenAsync(TokenRequestContext context,CancellationToken ct)=>throw new Azure.Identity.CredentialUnavailableException("synthetic");
    }
    private sealed class TestEnvironment : Microsoft.Extensions.Hosting.IHostEnvironment
    {
        public string EnvironmentName {get;set;}=""; public string ApplicationName {get;set;}="T054"; public string ContentRootPath {get;set;}="";
        public Microsoft.Extensions.FileProviders.IFileProvider ContentRootFileProvider {get;set;}=new Microsoft.Extensions.FileProviders.NullFileProvider();
    }
    internal static TokenCredential Credential() => new FakeCredential();
    private static FoundryRagChatIntentClassifier Create(HttpClient client) => new(client, Options.Create(new RagChatFoundryOptions { ApiKey="must-not-be-sent", Endpoint="https://old-model.invalid", Model="faro-chat" }), Credential());
    private static void Valid(string action, string? reformulated, string message)
    {
        var handler = new Handler(HttpStatusCode.OK, JsonSerializer.Serialize(new { output_text=JsonSerializer.Serialize(new { accion=action, consultaReformulada=reformulated, mensajeAlUsuario=message }) }));
        using var client = new HttpClient(handler);
        var result = Create(client).ClassifyAsync("consulta sintética", CancellationToken.None).GetAwaiter().GetResult();
        if (result != new RagChatAgentResponse(action,reformulated,message)) throw new Exception("Agent text changed.");
        if (handler.Calls != 1 || handler.Version != "5" || handler.ApiKey || handler.Authorization != "Bearer synthetic-app-token" ||
            handler.Uri != "https://marvi-mno3bsdf-eastus2.services.ai.azure.com/api/projects/marvi-mno3bsdf-eastus2-project/agents/faro-control-accesos/endpoint/protocols/openai/responses?api-version=v1") throw new Exception("Wrong provider request.");
        using var body = JsonDocument.Parse(handler.Body!);
        var input = body.RootElement.GetProperty("input");
        var context = input[0].GetProperty("content")[0].GetProperty("text").GetString() ?? string.Empty;
        if (input.GetArrayLength() != 2 || input[0].GetProperty("role").GetString() != "developer" ||
            input[1].GetProperty("role").GetString() != "user" || input[1].GetProperty("content").GetString() != "consulta sintética" ||
            !context.StartsWith("Contexto estático de interpretación de Faro:\nFaro permite consultas de solo lectura", StringComparison.Ordinal) ||
            !context.Contains("Si la consulta pregunta por los roles de un usuario y dice «en [valor]», conserva literalmente [valor] como filtro de aplicación", StringComparison.Ordinal) ||
            !context.Contains("Cuando la acción sea «reintentar», `consultaReformulada` debe conservar literalmente cada correo, código, nombre y filtro explícito", StringComparison.Ordinal) ||
            body.RootElement.GetProperty("store").GetBoolean() || body.RootElement.GetProperty("tool_choice").GetString() != "none" ||
            body.RootElement.TryGetProperty("model",out _) || body.RootElement.TryGetProperty("previous_response_id",out _)) throw new Exception("Input context or minimal request contract changed.");
    }
    private static void AgentContext()
    {
        const string question = "Qué roles tiene el usasario qa.chat68.carlos@example.test en REVANNCHA?";
        const string reformulated = "Qué roles tiene el usuario qa.chat68.carlos@example.test en REVANNCHA?";
        var handler = new Handler(HttpStatusCode.OK, JsonSerializer.Serialize(new { output_text = JsonSerializer.Serialize(new { accion = "reintentar", consultaReformulada = reformulated, mensajeAlUsuario = "Consultaré el catálogo." }) }));
        using var client = new HttpClient(handler);
        var result = Create(client).ClassifyAsync(question, CancellationToken.None).GetAwaiter().GetResult();
        using var body = JsonDocument.Parse(handler.Body!);
        var input = body.RootElement.GetProperty("input");
        var context = input[0].GetProperty("content")[0].GetProperty("text").GetString() ?? string.Empty;
        if (result.Accion != "reintentar" || result.ConsultaReformulada != reformulated || handler.Calls != 1 || handler.Version != "5" ||
            input.GetArrayLength() != 2 || input[0].GetProperty("role").GetString() != "developer" ||
            !context.StartsWith("Contexto estático de interpretación de Faro:\n", StringComparison.Ordinal) ||
            !context.Contains("como filtro de aplicación y no preguntes si es una aplicación", StringComparison.Ordinal) ||
            !context.Contains("Si no puedes conservar esos valores y filtros, devuelve «aclarar»", StringComparison.Ordinal) ||
            input[1].GetProperty("role").GetString() != "user" || input[1].GetProperty("content").GetString() != question ||
            context.Contains("@", StringComparison.Ordinal) || context.Contains("SPEC006CHAT68QA", StringComparison.Ordinal))
            throw new Exception("The v4 request must separate neutral developer context from the literal user message.");
    }
    private static void T078UserTypoCorrectionContract()
    {
        foreach (var typo in new[] { "ussuario", "ususario" })
        {
            var original = $"Busca el {typo} JUAN en REVANNCHA";
            const string reformulated = "Busca el usuario JUAN en REVANNCHA";
            var handler = new Handler(HttpStatusCode.OK, JsonSerializer.Serialize(new
            {
                output_text = JsonSerializer.Serialize(new
                {
                    accion = "reintentar", consultaReformulada = reformulated, mensajeAlUsuario = "Consultaré el catálogo."
                })
            }));
            using var client = new HttpClient(handler);
            var result = Create(client).ClassifyAsync(original, CancellationToken.None).GetAwaiter().GetResult();
            using var body = JsonDocument.Parse(handler.Body!);
            var input = body.RootElement.GetProperty("input");
            var context = input[0].GetProperty("content")[0].GetProperty("text").GetString() ?? string.Empty;
            if (result.Accion != "reintentar" || result.ConsultaReformulada != reformulated || handler.Calls != 1 || handler.Version != "5" ||
                input.GetArrayLength() != 2 || input[1].GetProperty("content").GetString() != original ||
                !context.Contains("«ussuario» o «ususario»", StringComparison.Ordinal) ||
                !context.Contains("debes reemplazar únicamente ese token", StringComparison.Ordinal) ||
                !context.Contains("devolver la acción «reintentar»", StringComparison.Ordinal) ||
                !context.Contains("Conserva literalmente el término buscado", StringComparison.Ordinal) ||
                !context.Contains("no preguntes si el término es nombre visible o username", StringComparison.Ordinal) ||
                body.RootElement.TryGetProperty("model", out _) || body.RootElement.TryGetProperty("tools", out _))
                throw new Exception($"Synthetic {typo} case must request v5 once and preserve the term/filter under the unchanged JSON contract.");
        }
    }
    private static void Invalid(object body) => Rejects(JsonSerializer.Serialize(body));
    private static void Rejects(string text)
    {
        var handler = new Handler(HttpStatusCode.OK,JsonSerializer.Serialize(new { output_text=text }));
        using var client = new HttpClient(handler);
        try { Create(client).ClassifyAsync("consulta",CancellationToken.None).GetAwaiter().GetResult(); throw new Exception("Invalid contract accepted."); }
        catch(JsonException) { if(handler.Calls != 1) throw new Exception("Unexpected retry."); }
    }
    private static void Failure(HttpStatusCode status, string code)
    {
        var handler = new Handler(status,"{}"); using var client = new HttpClient(handler);
        try { Create(client).ClassifyAsync("consulta",CancellationToken.None).GetAwaiter().GetResult(); throw new Exception("Failure accepted."); }
        catch(RagChatProviderException e) when(e.Code==code && e.StatusCode==(int)status) { if(handler.Calls!=1) throw new Exception("Unexpected retry."); }
    }
    private sealed class FakeCredential : TokenCredential
    {
        public override AccessToken GetToken(TokenRequestContext context,CancellationToken ct)
        { if(context.Scopes is not ["https://ai.azure.com/.default"]) throw new Exception("Wrong scope."); return new("synthetic-app-token",DateTimeOffset.UtcNow.AddMinutes(5)); }
        public override ValueTask<AccessToken> GetTokenAsync(TokenRequestContext context,CancellationToken ct) => new(GetToken(context,ct));
    }
    private sealed class Handler(HttpStatusCode status,string response) : HttpMessageHandler
    {
        public int Calls; public string? Version,Authorization,Uri,Body; public bool ApiKey;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
        { Calls++; Version=request.Headers.GetValues("x-agent-version-override").Single(); Authorization=request.Headers.Authorization?.ToString(); ApiKey=request.Headers.Contains("api-key"); Uri=request.RequestUri?.AbsoluteUri; Body=await request.Content!.ReadAsStringAsync(ct); return new(status){Content=new StringContent(response,Encoding.UTF8,"application/json")}; }
    }
}
