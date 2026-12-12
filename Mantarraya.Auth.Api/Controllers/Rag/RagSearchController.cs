using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Mantarraya.Auth.Api.Models;
using Mantarraya.Auth.Api.Models.Vision;
using Mantarraya.Auth.Api.Services;

namespace Mantarraya.Auth.Api.Controllers.Rag
{
    [ApiController]
    [Route("api/rag/search")]
    [ApiExplorerSettings(GroupName = "RAG-Refacciones")]
    public class RagSearchController : ControllerBase
    {
        private readonly AzureSearchService _search;
        private readonly IVisionService _visionService;

        public RagSearchController(AzureSearchService search, IVisionService visionService)
        {
            _search = search;
            _visionService = visionService;
        }

        [HttpGet]
        [Authorize(Policy = "PartSearch")]
        public async Task<IActionResult> Search([FromQuery] string q, [FromQuery] int top = 10)
        {
            if (top <= 0)
            {
                top = 9999;
            }

            if (string.IsNullOrWhiteSpace(q))
            {
                return BadRequest("Query parameter 'q' is required.");
            }

            var items = await _search.SearchAsync(q, top);

            return Ok(new
            {
                query = q,
                top,
                items = GetItemsForCurrentUser(items)
            });
        }

        [HttpPost("search-by-image")]
        [Authorize(Policy = "PartSearch")]
        [Consumes("multipart/form-data")]
        public async Task<IActionResult> SearchByImage([FromForm] IdentifyPartRequest request, CancellationToken cancellationToken)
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
                var query = identifiedPart.AzureName;
                const int top = 9999;

                var items = await _search.SearchAsync(query, top);

                return Ok(new
                {
                    query,
                    top,
                    items = GetItemsForCurrentUser(items)
                });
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

        private object GetItemsForCurrentUser(IReadOnlyList<SearchPartDocument> items)
        {
            if (!User.IsInRole("GUEST"))
            {
                return items;
            }

            // Do not send price or discount data to GUEST clients at all.
            return items.Select(item => new
            {
                item.Id,
                item.PartId,
                item.PartNumber,
                item.Name,
                item.CategoryName,
                item.BrandName,
                item.ManufacturerName,
                item.ShortDescription,
                item.Content,
                item.SmallImagePaths,
                item.LargeImagePaths,
                item.IsActive,
                item.LastUpdated
            }).ToList();
        }
    }
}
