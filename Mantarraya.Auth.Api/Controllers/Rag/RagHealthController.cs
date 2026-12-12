using Microsoft.AspNetCore.Mvc;

namespace Mantarraya.Auth.Api.Controllers.Rag
{
    [ApiController]
    [Route("api/rag/health")]
    [ApiExplorerSettings(GroupName = "RAG-Refacciones")]
    public class RagHealthController : ControllerBase
    {
        [HttpGet]
        public IActionResult Get()
        {
            return Ok(new
            {
                status = "ok",
                timeUtc = DateTime.UtcNow
            });
        }
    }
}
