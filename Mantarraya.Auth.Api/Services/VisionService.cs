using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Mantarraya.Auth.Api.Models.Vision;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;

namespace Mantarraya.Auth.Api.Services
{
    public class VisionService : IVisionService
    {
        private const string DefaultContentType = "image/jpeg";
        private const string IdentifySystemPrompt = """
Eres un identificador visual de refacciones de tractocamion.

Tu tarea:
Ver una imagen y responder SOLO con el nombre de la pieza principal.

Reglas:
- Responde SOLO una linea.
- No expliques.
- No uses comillas.
- No agregues texto extra.
- Responde el nombre mas probable de la pieza visible.
- Si no puedes identificar con suficiente confianza, responde: No identificado
""";

        private const string DescriptionSystemPrompt = """
Eres un asistente tecnico de refacciones.

Tu tarea:
Recibir el nombre de una pieza y devolver una descripcion corta en espanol.

Reglas:
- Responde SOLO una linea.
- No uses comillas.
- No agregues texto extra.
- Maximo 12 palabras.
- Si el nombre es No identificado, responde: No identificado
""";

        private static readonly string[] AllowedLabelsArray =
        {
            "Llanta (neumático)",
            "Rin",
            "Filtro de aceite",
            "Filtro de diésel",
            "Filtro de aire",
            "Balatas / Pastillas de freno",
            "Disco de freno",
            "Tambor de freno",
            "Cámara de freno",
            "Alternador",
            "Marcha / Motor de arranque",
            "Batería",
            "Amortiguador",
            "Bolsa de aire (suspensión)",
            "Banda / Correa",
            "Manguera",
            "Radiador",
            "Turbo",
            "Bomba de agua",
            "Sensor",
            "No identificado"
        };

        private static readonly IReadOnlyDictionary<string, string> AllowedLabels =
            BuildAllowedLabels();

        private readonly HttpClient _httpClient;
        private readonly AzureOpenAIOptions _options;

        public VisionService(HttpClient httpClient, IOptions<AzureOpenAIOptions> options)
        {
            _httpClient = httpClient;
            _options = options.Value;
        }

        public async Task<IdentifyPartResponse> IdentifyPartAsync(IFormFile image, CancellationToken cancellationToken = default)
        {
            if (image == null || image.Length == 0)
            {
                throw new ArgumentException("The 'image' file is required and must have content.", nameof(image));
            }

            ValidateConfiguration();

            byte[] imageBytes;
            await using (var stream = image.OpenReadStream())
            await using (var memoryStream = new MemoryStream())
            {
                await stream.CopyToAsync(memoryStream, cancellationToken);
                imageBytes = memoryStream.ToArray();
            }

            var contentType = string.IsNullOrWhiteSpace(image.ContentType) ? DefaultContentType : image.ContentType;
            var base64Image = Convert.ToBase64String(imageBytes);
            var dataUrl = $"data:{contentType};base64,{base64Image}";

            var assistantResponse = await SendChatCompletionAsync(
                new object[]
                {
                    new
                    {
                        role = "system",
                        content = IdentifySystemPrompt
                    },
                    new
                    {
                        role = "user",
                        content = new object[]
                        {
                            new
                            {
                                type = "text",
                                text = "Identifica visualmente la refacción principal mostrada en la imagen."
                            },
                            new
                            {
                                type = "image_url",
                                image_url = new
                                {
                                    url = dataUrl,
                                    detail = "auto"
                                }
                            }
                        }
                    }
                },
                maxTokens: 20,
                cancellationToken);

            var azureName = ExtractFirstLine(assistantResponse);
            var normalizedLabel = NormalizeLabel(azureName);
            var azureDescriptionEs = await BuildSpanishDescriptionAsync(azureName, cancellationToken);

            return new IdentifyPartResponse
            {
                Name = normalizedLabel,
                AzureName = azureName,
                AzureDescriptionEs = azureDescriptionEs
            };
        }

        private void ValidateConfiguration()
        {
            if (string.IsNullOrWhiteSpace(_options.Endpoint) ||
                string.IsNullOrWhiteSpace(_options.ApiKey) ||
                string.IsNullOrWhiteSpace(_options.Deployment) ||
                string.IsNullOrWhiteSpace(_options.ApiVersion) ||
                _options.Endpoint.Contains("TU-ENDPOINT", StringComparison.OrdinalIgnoreCase) ||
                _options.ApiKey.Equals("TU_API_KEY", StringComparison.OrdinalIgnoreCase) ||
                !Uri.TryCreate(_options.Endpoint, UriKind.Absolute, out _))
            {
                throw new InvalidOperationException(
                    "Azure OpenAI configuration is missing or contains placeholder values in section 'AzureOpenAI'.");
            }
        }

        private async Task<string> BuildSpanishDescriptionAsync(string azureName, CancellationToken cancellationToken)
        {
            if (string.IsNullOrWhiteSpace(azureName) ||
                azureName.Equals("No identificado", StringComparison.OrdinalIgnoreCase))
            {
                return "No identificado";
            }

            var descriptionResponse = await SendChatCompletionAsync(
                new object[]
                {
                    new
                    {
                        role = "system",
                        content = DescriptionSystemPrompt
                    },
                    new
                    {
                        role = "user",
                        content = $"Describe brevemente en español la siguiente refacción: {azureName}"
                    }
                },
                maxTokens: 30,
                cancellationToken);

            var description = ExtractFirstLine(descriptionResponse);
            return string.IsNullOrWhiteSpace(description) ? "No identificado" : description;
        }

        private async Task<string> SendChatCompletionAsync(object[] messages, int maxTokens, CancellationToken cancellationToken)
        {
            var requestUri =
                $"{_options.Endpoint.TrimEnd('/')}/openai/deployments/{_options.Deployment}/chat/completions?api-version={_options.ApiVersion}";

            var requestBody = new
            {
                messages,
                temperature = 0,
                max_tokens = maxTokens
            };

            using var request = new HttpRequestMessage(HttpMethod.Post, requestUri);
            request.Headers.Add("api-key", _options.ApiKey);
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            request.Content = new StringContent(
                JsonSerializer.Serialize(requestBody),
                Encoding.UTF8,
                "application/json");

            using var response = await _httpClient.SendAsync(request, cancellationToken);
            var responseContent = await response.Content.ReadAsStringAsync(cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                var azureMessage = ExtractAzureErrorMessage(responseContent);
                throw new InvalidOperationException(
                    $"Azure OpenAI returned an error ({(int)response.StatusCode}): {azureMessage}");
            }

            return ExtractAssistantContent(responseContent);
        }

        private static string ExtractAzureErrorMessage(string responseContent)
        {
            if (string.IsNullOrWhiteSpace(responseContent))
            {
                return "Empty response body.";
            }

            try
            {
                using var document = JsonDocument.Parse(responseContent);
                if (document.RootElement.TryGetProperty("error", out var errorElement) &&
                    errorElement.TryGetProperty("message", out var messageElement) &&
                    messageElement.ValueKind == JsonValueKind.String)
                {
                    return messageElement.GetString() ?? "Unknown Azure OpenAI error.";
                }
            }
            catch (JsonException)
            {
            }

            return responseContent;
        }

        private static string ExtractAssistantContent(string responseContent)
        {
            try
            {
                using var document = JsonDocument.Parse(responseContent);

                if (!document.RootElement.TryGetProperty("choices", out var choicesElement) ||
                    choicesElement.ValueKind != JsonValueKind.Array ||
                    choicesElement.GetArrayLength() == 0)
                {
                    throw new InvalidOperationException("Azure OpenAI response did not contain choices.");
                }

                var firstChoice = choicesElement[0];
                if (!firstChoice.TryGetProperty("message", out var messageElement))
                {
                    throw new InvalidOperationException("Azure OpenAI response did not contain a message.");
                }

                if (!messageElement.TryGetProperty("content", out var contentElement))
                {
                    throw new InvalidOperationException("Azure OpenAI response did not contain content.");
                }

                if (contentElement.ValueKind == JsonValueKind.String)
                {
                    return contentElement.GetString() ?? string.Empty;
                }

                if (contentElement.ValueKind == JsonValueKind.Array)
                {
                    foreach (var item in contentElement.EnumerateArray())
                    {
                        if (item.TryGetProperty("type", out var typeElement) &&
                            typeElement.ValueKind == JsonValueKind.String &&
                            string.Equals(typeElement.GetString(), "text", StringComparison.OrdinalIgnoreCase) &&
                            item.TryGetProperty("text", out var textElement) &&
                            textElement.ValueKind == JsonValueKind.String)
                        {
                            return textElement.GetString() ?? string.Empty;
                        }
                    }
                }
            }
            catch (JsonException ex)
            {
                throw new InvalidOperationException("Azure OpenAI response could not be parsed.", ex);
            }

            throw new InvalidOperationException("Azure OpenAI response did not contain readable text content.");
        }

        private static string ExtractFirstLine(string assistantResponse)
        {
            return assistantResponse
                .Replace("\r\n", "\n", StringComparison.Ordinal)
                .Split('\n', 2, StringSplitOptions.None)[0]
                .Trim();
        }

        private static string NormalizeLabel(string assistantFirstLine)
        {
            var firstLine = ExtractFirstLine(assistantFirstLine);

            if (AllowedLabels.TryGetValue(firstLine, out var canonicalLabel))
            {
                return canonicalLabel;
            }

            return "No identificado";
        }

        private static IReadOnlyDictionary<string, string> BuildAllowedLabels()
        {
            var labels = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            foreach (var label in AllowedLabelsArray)
            {
                labels[label] = label;
                labels[RemoveDiacritics(label)] = label;
            }

            return labels;
        }

        private static string RemoveDiacritics(string value)
        {
            return value
                .Replace("á", "a", StringComparison.OrdinalIgnoreCase)
                .Replace("é", "e", StringComparison.OrdinalIgnoreCase)
                .Replace("í", "i", StringComparison.OrdinalIgnoreCase)
                .Replace("ó", "o", StringComparison.OrdinalIgnoreCase)
                .Replace("ú", "u", StringComparison.OrdinalIgnoreCase)
                .Replace("ñ", "n", StringComparison.OrdinalIgnoreCase);
        }
    }
}
