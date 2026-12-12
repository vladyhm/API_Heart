using System.Net;
using System.Text;
using Mantarraya.Auth.Api.Models.Contact;
using Mantarraya.Auth.Api.Services;
using Microsoft.AspNetCore.Mvc;

namespace Mantarraya.Auth.Api.Controllers.Notifications
{
    [ApiController]
    [Route("api/contact")]
    [ApiExplorerSettings(GroupName = "Notifications")]
    public sealed class ContactController : ControllerBase
    {
        private readonly IEmailQueue _emailQueue;
        private readonly IConfiguration _configuration;
        private readonly IWebHostEnvironment _environment;

        public ContactController(
            IEmailQueue emailQueue,
            IConfiguration configuration,
            IWebHostEnvironment environment)
        {
            _emailQueue = emailQueue;
            _configuration = configuration;
            _environment = environment;
        }

        [HttpPost("send-message")]
        public async Task<IActionResult> SendMessage(
            [FromBody] SendContactMessageRequest request,
            CancellationToken cancellationToken)
        {
            if (string.IsNullOrWhiteSpace(request.FullName))
            {
                return BadRequest("FullName is required.");
            }

            if (string.IsNullOrWhiteSpace(request.Email))
            {
                return BadRequest("Email is required.");
            }

            if (!IsValidEmail(request.Email))
            {
                return BadRequest("Email is invalid.");
            }

            if (string.IsNullOrWhiteSpace(request.Phone))
            {
                return BadRequest("Phone is required.");
            }

            if (string.IsNullOrWhiteSpace(request.Message))
            {
                return BadRequest("Message is required.");
            }

            var to = _configuration["Contact:ToEmail"];
            if (string.IsNullOrWhiteSpace(to))
            {
                return StatusCode(StatusCodes.Status500InternalServerError, "Missing Contact:ToEmail configuration.");
            }

            var bcc = GetRegistrationEmailBccList();
            var subject = "Nuevo mensaje de contacto - Mar Virtual";
            var htmlBody = await BuildHtmlBodyAsync(request);

            await _emailQueue.QueueAsync(
                new QueuedEmailMessage(
                    to,
                    Cc: null,
                    Bcc: bcc,
                    subject,
                    htmlBody),
                cancellationToken);

            return Ok(new
            {
                success = true,
                message = "Contact message queued successfully."
            });
        }

        private static bool IsValidEmail(string email)
        {
            try
            {
                _ = new System.Net.Mail.MailAddress(email);
                return true;
            }
            catch
            {
                return false;
            }
        }

        private async Task<string> BuildHtmlBodyAsync(SendContactMessageRequest request)
        {
            var fullName = WebUtility.HtmlEncode(request.FullName.Trim());
            var email = WebUtility.HtmlEncode(request.Email.Trim());
            var phone = WebUtility.HtmlEncode(request.Phone.Trim());
            var message = WebUtility.HtmlEncode(request.Message.Trim()).Replace("\n", "<br />");

            var template = await ReadTemplateAsync("ContactoMarVirtual.html");

            return template
                .Replace("{{FULL_NAME}}", fullName, StringComparison.Ordinal)
                .Replace("{{EMAIL}}", email, StringComparison.Ordinal)
                .Replace("{{PHONE}}", phone, StringComparison.Ordinal)
                .Replace("{{MESSAGE}}", message, StringComparison.Ordinal);
        }

        private async Task<string> ReadTemplateAsync(string fileName)
        {
            var candidates = new[]
            {
                Path.Combine(_environment.ContentRootPath, "Utilerias", fileName),
                Path.Combine(AppContext.BaseDirectory, "Utilerias", fileName),
                Path.Combine(Directory.GetCurrentDirectory(), "Utilerias", fileName)
            };

            var path = candidates.FirstOrDefault(System.IO.File.Exists);
            if (path == null)
            {
                throw new FileNotFoundException($"HTML template not found: {fileName}");
            }

            return await System.IO.File.ReadAllTextAsync(path, Encoding.UTF8);
        }

        private List<string>? GetRegistrationEmailBccList()
        {
            var raw = _configuration["Auth:RegistrationEmailBcc"];
            if (string.IsNullOrWhiteSpace(raw))
            {
                return null;
            }

            var recipients = raw
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Where(x => !string.IsNullOrWhiteSpace(x))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            return recipients.Count == 0 ? null : recipients;
        }
    }
}
