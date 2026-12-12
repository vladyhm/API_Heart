using System.Threading.Channels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Mantarraya.Auth.Api.Services
{
    public sealed record QueuedEmailMessage(
        string To,
        IEnumerable<string>? Cc,
        IEnumerable<string>? Bcc,
        string Subject,
        string HtmlBody);

    public interface IEmailQueue
    {
        ValueTask QueueAsync(QueuedEmailMessage message, CancellationToken cancellationToken);
    }

    public sealed class EmailBackgroundQueue : BackgroundService, IEmailQueue
    {
        private readonly Channel<QueuedEmailMessage> _channel;
        private readonly IServiceScopeFactory _scopeFactory;
        private readonly ILogger<EmailBackgroundQueue> _logger;

        public EmailBackgroundQueue(IServiceScopeFactory scopeFactory, ILogger<EmailBackgroundQueue> logger)
        {
            _scopeFactory = scopeFactory;
            _logger = logger;
            _channel = Channel.CreateUnbounded<QueuedEmailMessage>(new UnboundedChannelOptions
            {
                SingleReader = true,
                SingleWriter = false
            });
        }

        public ValueTask QueueAsync(QueuedEmailMessage message, CancellationToken cancellationToken)
        {
            if (message is null)
            {
                throw new ArgumentNullException(nameof(message));
            }

            return _channel.Writer.WriteAsync(message, cancellationToken);
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            await foreach (var message in _channel.Reader.ReadAllAsync(stoppingToken))
            {
                try
                {
                    using var scope = _scopeFactory.CreateScope();
                    var emailService = scope.ServiceProvider.GetRequiredService<AcsEmailService>();

                    await emailService.SendHtmlAsync(
                        message.To,
                        message.Cc,
                        message.Bcc,
                        message.Subject,
                        message.HtmlBody,
                        stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Failed to send queued registration email to {Email}.", message.To);
                }
            }
        }
    }
}
