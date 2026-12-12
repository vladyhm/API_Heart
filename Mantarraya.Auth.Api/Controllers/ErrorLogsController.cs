using Mantarraya.Auth.Api.Data;
using Mantarraya.Auth.Api.Models.ErrorLogs;
using Microsoft.AspNetCore.Mvc;

namespace Mantarraya.Auth.Api.Controllers
{
    [ApiController]
    [Route("api/error-logs")]
    [ApiExplorerSettings(GroupName = "Logs")]
    public sealed class ErrorLogsController : ControllerBase
    {
        private readonly ErrorLogsRepository _repository;

        public ErrorLogsController(ErrorLogsRepository repository)
        {
            _repository = repository;
        }

        [HttpPost]
        public async Task<IActionResult> Save([FromBody] SaveErrorLogRequest request)
        {
            if (string.IsNullOrWhiteSpace(request.Screen))
            {
                return BadRequest("Screen is required.");
            }

            if (string.IsNullOrWhiteSpace(request.Button))
            {
                return BadRequest("Button is required.");
            }

            if (string.IsNullOrWhiteSpace(request.Error))
            {
                return BadRequest("Error is required.");
            }

            var userIdentifier = request.ResolveUserIdentifier();
            if (string.IsNullOrWhiteSpace(userIdentifier))
            {
                return BadRequest("UserEmail or usuario/correoelectronico is required.");
            }

            try
            {
                await _repository.SaveAsync(
                    request.Screen,
                    request.Button,
                    request.CustomError,
                    request.Error,
                    userIdentifier);

                return Ok(new
                {
                    success = true,
                    message = "Error log saved successfully."
                });
            }
            catch (Exception ex)
            {
                return StatusCode(StatusCodes.Status500InternalServerError, new
                {
                    success = false,
                    message = "An unexpected error occurred while saving the error log.",
                    detail = ex.Message
                });
            }
        }
    }
}
