using Azure;
using Azure.Communication.Email;

namespace Mantarraya.Auth.Api.Services
{
    public sealed class AcsEmailService
    {
        private readonly IConfiguration _configuration;

        public AcsEmailService(IConfiguration configuration)
        {
            _configuration = configuration;
        }

        public async Task<EmailSendResult> SendHtmlAsync(
            string to,
            IEnumerable<string>? cc,
            IEnumerable<string>? bcc,
            string subject,
            string htmlBody,
            CancellationToken cancellationToken)
        {
            var connectionString = _configuration["AzureCommunicationEmail:ConnectionString"];
            var from = _configuration["AzureCommunicationEmail:From"];

            if (string.IsNullOrWhiteSpace(connectionString))
            {
                throw new InvalidOperationException("Missing AzureCommunicationEmail:ConnectionString configuration.");
            }

            if (string.IsNullOrWhiteSpace(from))
            {
                throw new InvalidOperationException("Missing AzureCommunicationEmail:From configuration.");
            }

            var toRecipients = BuildRecipients(new[] { to });
            var ccRecipients = BuildRecipients(cc);
            var bccRecipients = BuildRecipients(bcc);

            var content = new EmailContent(subject)
            {
                Html = htmlBody
            };

            var recipients = new EmailRecipients(toRecipients, ccRecipients, bccRecipients);
            var message = new EmailMessage(from, recipients, content);

            var client = new EmailClient(connectionString);
            var operation = await client.SendAsync(WaitUntil.Completed, message, cancellationToken);

            return operation.Value;
        }

        private static List<EmailAddress> BuildRecipients(IEnumerable<string>? rawRecipients)
        {
            if (rawRecipients == null)
            {
                return new List<EmailAddress>();
            }

            return rawRecipients
                .Where(x => !string.IsNullOrWhiteSpace(x))
                .Select(x => new EmailAddress(x.Trim()))
                .ToList();
        }
    }
}
