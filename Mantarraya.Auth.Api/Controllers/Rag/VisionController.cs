using Mantarraya.Auth.Api.Models.Vision;
using Mantarraya.Auth.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Mantarraya.Auth.Api.Controllers.Rag
{
    [ApiController]
    [Route("api/rag")]
    [ApiExplorerSettings(GroupName = "RAG-Refacciones")]
    public class VisionController : ControllerBase
    {
        private readonly IVisionService _visionService;

        public VisionController(IVisionService visionService)
        {
            _visionService = visionService;
        }

        [HttpPost("ai-identify-part")]
        [Authorize]
        [Consumes("multipart/form-data")]
        [ProducesResponseType(typeof(IdentifyPartResponse), StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status400BadRequest)]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        public async Task<IActionResult> IdentifyPart([FromForm] IdentifyPartRequest request, CancellationToken cancellationToken)
        {
            var image = request.Image;
            if (image == null || image.Length == 0)
            {
                return BadRequest(new
                {
                    message = "The 'image' file is required and must have content."
                });
            }

            try
            {
                var identifiedPart = await _visionService.IdentifyPartAsync(image, cancellationToken);
                return Ok(identifiedPart);
            }
            catch (ArgumentException ex)
            {
                return BadRequest(new
                {
                    message = ex.Message
                });
            }
            catch (Exception ex) when (ex is HttpRequestException || ex is InvalidOperationException)
            {
                return StatusCode(StatusCodes.Status500InternalServerError, new
                {
                    message = ex.Message
                });
            }
        }
    }
}
