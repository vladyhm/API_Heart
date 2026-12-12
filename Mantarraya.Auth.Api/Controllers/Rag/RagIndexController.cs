using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Mantarraya.Auth.Api.Data;
using Mantarraya.Auth.Api.Models;
using Mantarraya.Auth.Api.Services;

namespace Mantarraya.Auth.Api.Controllers.Rag
{
    [ApiController]
    [Route("api/rag/index")]
    [ApiExplorerSettings(GroupName = "RAG-Refacciones")]
    public class RagIndexController : ControllerBase
    {
        private readonly PartsRepository _partsRepository;
        private readonly IConfiguration _config;
        private readonly AzureSearchService _search;

        public RagIndexController(
            PartsRepository partsRepository,
            IConfiguration config,
            AzureSearchService search)
        {
            _partsRepository = partsRepository;
            _config = config;
            _search = search;
        }

        [HttpPost("sync")]
        [Authorize] // TODO: tighten to roles/policy (e.g. Roles = "ADMIN") when available.
        public async Task<IActionResult> Sync()
        {
            var maxRecords = _config.GetValue<int?>("Rag:MaxSyncRecords") ?? int.MaxValue;

            var parts = await _partsRepository.GetPartsAsync(
                top: maxRecords,
                updatedSinceUtc: null,
                onlyActive: true,
                orderByPartIdDesc: false);

            if (parts.Count == 0)
            {
                return Ok(new
                {
                    indexed = 0,
                    failed = 0,
                    fetched = 0,
                    message = "no data"
                });
            }

            var docs = parts.Select(p => new SearchPartDocument
            {
                Id = string.IsNullOrWhiteSpace(p.Id)
                    ? p.PartId.ToString()
                    : p.Id.Trim(),
                PartId = p.PartId,
                PartNumber = p.PartNumber,
                Name = p.Name,
                CategoryName = p.CategoryName,
                BrandName = p.BrandName,
                ManufacturerName = p.ManufacturerName,
                ShortDescription = p.ShortDescription,
                Content = p.Content ?? p.ShortDescription,
                Price = p.Price,
                DiscountPercentage = p.DiscountPercentage,
                DiscountedPrice = p.DiscountedPrice,
                RealDiscount = p.RealDiscount,
                HasDiscount = p.HasDiscount,
                SmallImagePaths = SplitPaths(p.SmallImagePaths),
                LargeImagePaths = SplitPaths(p.LargeImagePaths),
                IsActive = p.IsActive ? "true" : "false",
                LastUpdated = p.LastUpdatedUtc.ToString("O")
            });

            var (indexed, failed) = await _search.IndexDocumentsAsync(docs);

            return Ok(new
            {
                indexed,
                failed,
                fetched = parts.Count
            });
        }

        [HttpPost("apply-accent-analyzer")]
        [Authorize] // TODO: tighten to roles/policy (e.g. Roles = "ADMIN") when available.
        public async Task<IActionResult> ApplyAccentAnalyzer()
        {
            var (updated, message) = await _search.EnsureAccentFoldingAnalyzerAsync();
            return Ok(new
            {
                updated,
                message
            });
        }

        [HttpPost("recreate-index")]
        [Authorize] // TODO: tighten to roles/policy (e.g. Roles = "ADMIN") when available.
        public async Task<IActionResult> RecreateIndex()
        {
            var (recreated, message) = await _search.RecreateIndexWithAccentAnalyzerAsync();
            return Ok(new
            {
                recreated,
                message
            });
        }

        private static List<string> SplitPaths(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                return new List<string>();
            }

            return raw
                .Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .ToList();
        }
    }
}
