using Mantarraya.Auth.Api.Data;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Mantarraya.Auth.Api.Services
{
    public sealed class NotificationsDispatchService
    {
        private readonly NotificationsRepository _notificationsRepository;
        private readonly FirebasePushNotificationService _firebasePushNotificationService;
        private readonly IServiceScopeFactory _serviceScopeFactory;
        private readonly ILogger<NotificationsDispatchService> _logger;

        public NotificationsDispatchService(
            NotificationsRepository notificationsRepository,
            FirebasePushNotificationService firebasePushNotificationService,
            IServiceScopeFactory serviceScopeFactory,
            ILogger<NotificationsDispatchService> logger)
        {
            _notificationsRepository = notificationsRepository;
            _firebasePushNotificationService = firebasePushNotificationService;
            _serviceScopeFactory = serviceScopeFactory;
            _logger = logger;
        }

        public async Task<DispatchToUserResult> SendPushToUserAsync(
            Guid userId,
            string text,
            CancellationToken cancellationToken)
        {
            var devices = await _notificationsRepository.GetActiveFcmTokensByUserAsync(userId);
            if (devices.Count == 0)
            {
                return new DispatchToUserResult(
                    userId,
                    text,
                    0,
                    0,
                    0,
                    Array.Empty<FirebasePushNotificationService.PushDispatchItemResult>(),
                    false,
                    "No active FCM device registrations were found for the user.");
            }

            var result = await _firebasePushNotificationService.SendToUserDevicesAsync(
                devices.Select(x => x.PushToken).ToList(),
                text,
                cancellationToken);

            return new DispatchToUserResult(
                userId,
                text,
                devices.Count,
                result.SuccessCount,
                result.FailureCount,
                result.Results,
                result.FailureCount == 0,
                null);
        }

        public Task SendPushByActionInBackgroundAsync(string accion, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(accion))
            {
                throw new ArgumentException("Accion is required.", nameof(accion));
            }

            var normalizedAction = accion.Trim();

            _ = Task.Run(async () =>
            {
                try
                {
                    using var scope = _serviceScopeFactory.CreateScope();
                    var notificationsRepository = scope.ServiceProvider.GetRequiredService<NotificationsRepository>();
                    var notificationsDispatchService = scope.ServiceProvider.GetRequiredService<NotificationsDispatchService>();

                    var result = await notificationsRepository.GetNotificationRecipientsByActionAsync(normalizedAction);
                    if (result.Users.Count == 0 || string.IsNullOrWhiteSpace(result.Mensaje))
                    {
                        return;
                    }

                    foreach (var user in result.Users)
                    {
                        try
                        {
                            await notificationsDispatchService.SendPushToUserAsync(
                                user.UserId,
                                result.Mensaje,
                                CancellationToken.None);
                        }
                        catch (Exception ex)
                        {
                            _logger.LogError(
                                ex,
                                "Error sending push notification for action {Action} to user {UserId}.",
                                result.Accion,
                                user.UserId);
                        }
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogError(
                        ex,
                        "Error dispatching push notifications in background for action {Action}.",
                        normalizedAction);
                }
            }, CancellationToken.None);

            return Task.CompletedTask;
        }

        public sealed record DispatchToUserResult(
            Guid UserId,
            string RequestedText,
            int DeviceCount,
            int SentCount,
            int FailedCount,
            IReadOnlyList<FirebasePushNotificationService.PushDispatchItemResult> Results,
            bool Success,
            string? Message);
    }
}
