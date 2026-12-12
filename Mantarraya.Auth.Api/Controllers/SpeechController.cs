using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Mantarraya.Auth.Api.Controllers
{
    [ApiController]
    [Route("api/speech")]
    [ApiExplorerSettings(GroupName = "Auth")]
    public class SpeechController : ControllerBase
    {
        private const int SpeechTokenLifetimeMinutes = 10;

        private readonly IHttpClientFactory _httpClientFactory;
        private readonly IConfiguration _configuration;

        public SpeechController(
            IHttpClientFactory httpClientFactory,
            IConfiguration configuration)
        {
            _httpClientFactory = httpClientFactory;
            _configuration = configuration;
        }

        [Authorize]
        [HttpGet("token")]
        public async Task<IActionResult> GetSpeechToken()
        {
            var speechKey = _configuration["AZURE_SPEECH_KEY"];
            var speechRegion = _configuration["AZURE_SPEECH_REGION"];

            if (string.IsNullOrWhiteSpace(speechKey) ||
                string.IsNullOrWhiteSpace(speechRegion))
            {
                return StatusCode(StatusCodes.Status500InternalServerError, "Speech configuration is missing.");
            }

            var url = $"https://{speechRegion}.api.cognitive.microsoft.com/sts/v1.0/issueToken";

            try
            {
                var client = _httpClientFactory.CreateClient();

                using var request = new HttpRequestMessage(HttpMethod.Post, url);
                request.Headers.Add("Ocp-Apim-Subscription-Key", speechKey);
                request.Content = new StringContent(string.Empty);

                // Azure Speech STS returns a short-lived token for client SDK usage.
                var response = await client.SendAsync(request);

                if (!response.IsSuccessStatusCode)
                {
                    return StatusCode((int)response.StatusCode, "Could not generate speech token.");
                }

                var token = await response.Content.ReadAsStringAsync();

                if (string.IsNullOrWhiteSpace(token))
                {
                    return StatusCode(StatusCodes.Status500InternalServerError, "Could not generate speech token.");
                }

                return Ok(new
                {
                    token,
                    region = speechRegion,
                    expiresInMinutes = SpeechTokenLifetimeMinutes
                });
            }
            catch
            {
                return StatusCode(StatusCodes.Status500InternalServerError, "Unexpected error while generating speech token.");
            }
        }
    }
}
