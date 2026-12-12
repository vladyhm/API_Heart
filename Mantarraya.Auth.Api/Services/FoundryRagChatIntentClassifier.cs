using Azure.Core;
using Azure.Identity;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Mantarraya.Auth.Api.Models.RagMarVirtual;
using Microsoft.Extensions.Options;

namespace Mantarraya.Auth.Api.Services;

public sealed class FoundryRagChatIntentClassifier : IRagChatIntentClassifier
{
    private const string StaticInterpretationContext = """
        Contexto estático de interpretación de Faro:
        Faro permite consultas de solo lectura sobre estas entidades: compañías, aplicaciones, pantallas, roles, usuarios y dispositivos registrados. Las relaciones del catálogo son compañías con aplicaciones, aplicaciones con pantallas, pantallas con roles, roles con usuarios, aplicaciones con usuarios, usuarios con dispositivos registrados y pantallas visibles para un usuario según la relación de acceso aprobada.
        Interpreta variantes ortográficas comunes de palabras de consulta y de nombres de entidades/relaciones sólo cuando la intención sea inequívoca. Si una solicitud inequívoca y completa para buscar un usuario contiene «ussuario» o «ususario», debes reemplazar únicamente ese token por «usuario» y devolver la acción «reintentar». Conserva literalmente el término buscado, el resto de la pregunta y todos los filtros explícitos; no preguntes si el término es nombre visible o username. No agregues las erratas como alias. No corrijas nombres, códigos, usernames ni correos. Si no puedes conservar literalmente el término y cada filtro, devuelve «aclarar» sin consultar el catálogo. Conserva todos los filtros explícitos. Si la consulta pregunta por los roles de un usuario y dice «en [valor]», conserva literalmente [valor] como filtro de aplicación y no preguntes si es una aplicación. Si falta el valor o la sintaxis no permite identificar la entidad del filtro, pide aclarar únicamente ese dato.
        Cuando la acción sea «reintentar», `consultaReformulada` debe conservar literalmente cada correo, código, nombre y filtro explícito de la pregunta original, además de corregir únicamente palabras de consulta o entidades cuando la intención sea inequívoca. Si no puedes conservar esos valores y filtros, devuelve «aclarar» y pide solo el dato que falta.
        No determines resultados, existencia de registros ni permisos. No generes SQL. Devuelve únicamente el contrato JSON de acción aprobado.
        """;

    private readonly HttpClient _client;
    private readonly RagChatFoundryOptions _options;
    private readonly TokenCredential _credential;
    private readonly IHttpContextAccessor? _accessor;
    public const string AuthorizedCounterKey = "Faro.AgentCalls";
    public FoundryRagChatIntentClassifier(HttpClient client, IOptions<RagChatFoundryOptions> options, TokenCredential credential,
        IHttpContextAccessor? accessor = null)
    { _client = client; _options = options.Value; _credential = credential; _accessor = accessor; }

    public static TokenCredential CreateApplicationCredential()
    {
        static bool Has(string name) => !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(name));
        var credentials = new List<TokenCredential>();
        // EnvironmentCredential solo se habilita con configuración app secret/cert.
        // Excluye la variante username/password del SDK y cualquier sesión personal.
        if (Has("AZURE_TENANT_ID") && Has("AZURE_CLIENT_ID") &&
            (Has("AZURE_CLIENT_SECRET") || Has("AZURE_CLIENT_CERTIFICATE_PATH"))) credentials.Add(new EnvironmentCredential());
        if (Has("AZURE_TENANT_ID") && Has("AZURE_CLIENT_ID") && Has("AZURE_FEDERATED_TOKEN_FILE")) credentials.Add(new WorkloadIdentityCredential());
        credentials.Add(new ManagedIdentityCredential());
        return new ChainedTokenCredential(credentials.ToArray());
    }

    // Endpoint independiente de Endpoint/Model/ApiKey del proveedor anterior.
    public bool IsConfigured => TryEndpoint(out _);
    private bool TryEndpoint(out Uri? endpoint)
    {
        endpoint = null;
        if (!Uri.TryCreate(_options.AgentEndpoint, UriKind.Absolute, out var uri) || uri.Scheme != "https" ||
            uri.Port != 443 || !uri.Host.EndsWith(".services.ai.azure.com", StringComparison.OrdinalIgnoreCase) ||
            uri.UserInfo.Length != 0 || uri.Query.Length != 0 || uri.Fragment.Length != 0 ||
            !Regex.IsMatch(uri.AbsolutePath, @"^/api/projects/[A-Za-z0-9._~-]+/agents/faro-control-accesos/endpoint/protocols/openai/responses$")) return false;
        endpoint = new Uri(uri.AbsoluteUri + "?api-version=v1");
        return true;
    }

    public async Task<RagChatAgentResponse> ClassifyAsync(string question, CancellationToken ct)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(Math.Clamp(_options.AgentTimeoutSeconds, 1, 120)));
        ct = deadline.Token;
        if (!TryEndpoint(out var endpoint)) throw new RagChatProviderException(503, "FARO_CHAT_NOT_CONFIGURED");
        AccessToken token;
        try { token = await _credential.GetTokenAsync(new TokenRequestContext(["https://ai.azure.com/.default"]), ct); }
        catch (CredentialUnavailableException ex)
        {
            ReportIdentityFailure(ex, "CREDENTIAL_UNAVAILABLE");
            throw new RagChatProviderException(503, "FOUNDRY_IDENTITY_UNAVAILABLE");
        }
        catch (AuthenticationFailedException ex)
        {
            ReportIdentityFailure(ex, "AUTHENTICATION_FAILED");
            throw new RagChatProviderException(503, "FOUNDRY_IDENTITY_UNAVAILABLE");
        }
        using var request = new HttpRequestMessage(HttpMethod.Post, endpoint);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token.Token);
        request.Headers.Add("x-agent-version-override", "5");
        request.Content = new StringContent(JsonSerializer.Serialize(new
        {
            input = BuildAgentInput(question),
            store = false,
            stream = false,
            tool_choice = "none"
        }), Encoding.UTF8, "application/json");
        HttpResponseMessage response;
        if (_accessor?.HttpContext is { } context && context.Items.TryGetValue(AuthorizedCounterKey, out var calls) && calls is int)
        {
            context.Items[AuthorizedCounterKey] = 1;
            context.Response.Headers["X-Faro-Agent-Calls"] = "1";
        }
        try { response = await _client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct); }
        catch (HttpRequestException) { throw new RagChatProviderException(503, "FOUNDRY_UNAVAILABLE"); }
        using (response)
        {
            if (response.StatusCode == (HttpStatusCode)429) throw new RagChatProviderException(429, "FOUNDRY_RATE_LIMITED");
            if (!response.IsSuccessStatusCode) throw new RagChatProviderException((int)response.StatusCode,
                (int)response.StatusCode >= 500 ? "FOUNDRY_UNAVAILABLE" : "FOUNDRY_REQUEST_REJECTED");
            await using var stream = await response.Content.ReadAsStreamAsync(ct);
            using var bounded = new MemoryStream();
            byte[] buffer = new byte[8192]; int read;
            while ((read = await stream.ReadAsync(buffer, ct)) != 0)
            {
                if (bounded.Length + read > 1024 * 1024) throw new JsonException("Agent response too large.");
                bounded.Write(buffer, 0, read);
            }
            try
            {
                using var doc = JsonDocument.Parse(bounded.ToArray());
                return Parse(ReadText(doc.RootElement));
            }
            catch (InvalidOperationException) { throw new JsonException("Invalid agent response shape."); }
        }
    }

    private static object[] BuildAgentInput(string question) =>
    [
        new
        {
            type = "message",
            role = "developer",
            content = new[] { new { type = "input_text", text = StaticInterpretationContext } }
        },
        new
        {
            type = "message",
            role = "user",
            content = question
        }
    ];

    private void ReportIdentityFailure(Exception error, string fallback)
    {
        if (_accessor?.HttpContext is not { } context ||
            !context.Items.TryGetValue(AuthorizedCounterKey, out var calls) || calls is not int) return;
        // Solo se publica el código allowlist. Nunca el mensaje SDK, token o credencial.
        // La pila se inspecciona únicamente en memoria; no se persiste el texto de error.
        var pending = new Stack<Exception>();
        pending.Push(error);
        string result = fallback;
        int inspected = 0;
        while (pending.TryPop(out var current) && inspected++ < 32)
        {
            var code = Regex.Match(current.Message, @"\bAADSTS[0-9]{5,10}\b", RegexOptions.CultureInvariant);
            if (code.Success) { result = code.Value; break; }
            if (current is AggregateException aggregate)
                foreach (var inner in aggregate.InnerExceptions) pending.Push(inner);
            else if (current.InnerException is { } inner) pending.Push(inner);
        }
        context.Response.Headers["X-Faro-Identity-Error"] = result;
    }

    public static RagChatAgentResponse Validate(RagChatAgentResponse value)
    {
        if (value.Accion is not ("reintentar" or "aclarar" or "fuera_de_alcance") ||
            !Plain(value.MensajeAlUsuario) ||
            (value.Accion == "reintentar" && !Plain(value.ConsultaReformulada)) ||
            (value.ConsultaReformulada is not null && !Plain(value.ConsultaReformulada))) throw new JsonException("Invalid agent contract.");
        return value with { ConsultaReformulada = value.ConsultaReformulada?.Trim(), MensajeAlUsuario = value.MensajeAlUsuario.Trim() };
    }
    private static bool Plain(string? text) => !string.IsNullOrWhiteSpace(text) && text.Length <= 2000 &&
        !text.Any(char.IsControl) && !text.Contains('<') && !text.Contains('>');
    private static RagChatAgentResponse Parse(string text)
    {
        using var doc = JsonDocument.Parse(text);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object) throw new JsonException("Expected agent object.");
        var properties = root.EnumerateObject().ToArray();
        if (properties.Select(x => x.Name).Distinct(StringComparer.Ordinal).Count() != properties.Length ||
            !root.TryGetProperty("accion", out var action) || action.ValueKind != JsonValueKind.String ||
            !root.TryGetProperty("consultaReformulada", out var reformulated) || reformulated.ValueKind is not (JsonValueKind.Null or JsonValueKind.String) ||
            !root.TryGetProperty("mensajeAlUsuario", out var message) || message.ValueKind != JsonValueKind.String) throw new JsonException("Missing agent contract.");
        return Validate(new(action.GetString()!, reformulated.GetString(), message.GetString()!));
    }
    private static string ReadText(JsonElement root)
    {
        if (root.TryGetProperty("status", out var status) && status.GetString() != "completed") throw new JsonException("Agent response incomplete.");
        var texts = new List<string>();
        if (root.TryGetProperty("output", out var output) && output.ValueKind == JsonValueKind.Array)
            foreach (var item in output.EnumerateArray())
            {
                if (!item.TryGetProperty("type", out var type) || type.GetString() is not ("message" or "reasoning")) throw new JsonException("Agent tool execution is not permitted.");
                if (type.GetString() == "message" && item.TryGetProperty("content", out var content))
                    foreach (var part in content.EnumerateArray())
                        if (part.TryGetProperty("type", out var pt) && pt.GetString() == "output_text" && part.TryGetProperty("text", out var text) && text.ValueKind == JsonValueKind.String) texts.Add(text.GetString()!);
            }
        if (texts.Count > 0) return string.Concat(texts);
        if (root.TryGetProperty("output_text", out var direct) && direct.ValueKind == JsonValueKind.String) return direct.GetString()!;
        throw new JsonException("Agent response omitted text.");
    }
}
