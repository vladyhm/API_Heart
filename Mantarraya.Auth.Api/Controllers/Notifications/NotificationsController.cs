using Mantarraya.Auth.Api.Data;
using Mantarraya.Auth.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Mantarraya.Auth.Api.Controllers.Notifications
{
    [ApiController]
    [Route("api/notifications")]
    [ApiExplorerSettings(GroupName = "Notifications")]
    public class NotificationsController : ControllerBase
    {
        private readonly NotificationsDispatchService _notificationsDispatchService;

        public NotificationsController(
            NotificationsDispatchService notificationsDispatchService)
        {
            _notificationsDispatchService = notificationsDispatchService;
        }

        public sealed record SendUserPushRequest(Guid UserId, string Text);

        [HttpPost("send-push")]
        [Authorize]
        public async Task<IActionResult> SendPushToUser(
            [FromBody] SendUserPushRequest request,
            CancellationToken cancellationToken)
        {
            if (request.UserId == Guid.Empty)
            {
                return BadRequest("UserId is required.");
            }

            if (string.IsNullOrWhiteSpace(request.Text))
            {
                return BadRequest("Text is required.");
            }

            try
            {
                var result = await _notificationsDispatchService.SendPushToUserAsync(
                    request.UserId,
                    request.Text,
                    cancellationToken);

                if (result.DeviceCount == 0)
                {
                    return NotFound(new
                    {
                        success = false,
                        message = result.Message
                    });
                }

                return Ok(new
                {
                    success = result.Success,
                    userId = result.UserId,
                    requestedText = result.RequestedText,
                    deviceCount = result.DeviceCount,
                    sentCount = result.SentCount,
                    failedCount = result.FailedCount,
                    results = result.Results
                });
            }
            catch (InvalidOperationException ex)
            {
                return StatusCode(StatusCodes.Status500InternalServerError, new
                {
                    success = false,
                    message = ex.Message
                });
            }
            catch (Exception ex)
            {
                return StatusCode(StatusCodes.Status500InternalServerError, new
                {
                    success = false,
                    message = "An unexpected error occurred while sending the push notification.",
                    detail = ex.Message
                });
            }
        }
    }
}
