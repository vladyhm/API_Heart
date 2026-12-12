using System.Text.Json.Serialization;

namespace Mantarraya.Auth.Api.Models
{
    public class PartDocument
    {
        [JsonPropertyName("id")]
        public string Id { get; set; } = default!;

        [JsonPropertyName("part_id")]
        public int PartId { get; set; }

        [JsonPropertyName("part_number")]
        public string PartNumber { get; set; } = default!;

        [JsonPropertyName("name")]
        public string Name { get; set; } = default!;

        [JsonPropertyName("category_name")]
        public string CategoryName { get; set; } = default!;

        [JsonPropertyName("brand_name")]
        public string BrandName { get; set; } = default!;

        [JsonPropertyName("manufacturer_name")]
        public string ManufacturerName { get; set; } = default!;

        [JsonPropertyName("short_description")]
        public string? ShortDescription { get; set; }

        [JsonPropertyName("content")]
        public string? Content { get; set; }

        [JsonPropertyName("price")]
        public decimal Price { get; set; }

        [JsonPropertyName("discount_percentage")]
        public decimal DiscountPercentage { get; set; }

        [JsonPropertyName("discounted_price")]
        public decimal DiscountedPrice { get; set; }

        [JsonPropertyName("real_discount")]
        public decimal RealDiscount { get; set; }

        [JsonPropertyName("has_discount")]
        public bool HasDiscount { get; set; }

        [JsonPropertyName("small_image_paths")]
        public string? SmallImagePaths { get; set; }

        [JsonPropertyName("large_image_paths")]
        public string? LargeImagePaths { get; set; }

        [JsonPropertyName("is_active")]
        public bool IsActive { get; set; }

        [JsonPropertyName("extracted_utc")]
        public DateTime ExtractedUtc { get; set; }

        [JsonPropertyName("last_updated_utc")]
        public DateTime LastUpdatedUtc { get; set; }
    }
}
