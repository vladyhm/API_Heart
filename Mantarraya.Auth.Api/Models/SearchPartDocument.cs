using System.Text.Json.Serialization;

namespace Mantarraya.Auth.Api.Models
{
    // Matches Azure AI Search index field names (camelCase).
    public class SearchPartDocument
    {
        [JsonPropertyName("id")]
        public string Id { get; set; } = default!;

        [JsonPropertyName("partId")]
        public int PartId { get; set; }

        [JsonPropertyName("partNumber")]
        public string PartNumber { get; set; } = default!;

        [JsonPropertyName("name")]
        public string Name { get; set; } = default!;

        [JsonPropertyName("categoryName")]
        public string CategoryName { get; set; } = default!;

        [JsonPropertyName("brandName")]
        public string BrandName { get; set; } = default!;

        [JsonPropertyName("manufacturerName")]
        public string ManufacturerName { get; set; } = default!;

        [JsonPropertyName("shortDescription")]
        public string? ShortDescription { get; set; }

        [JsonPropertyName("content")]
        public string? Content { get; set; }

        [JsonPropertyName("price")]
        public decimal Price { get; set; }

        [JsonPropertyName("discountPercentage")]
        public decimal DiscountPercentage { get; set; }

        [JsonPropertyName("discountedPrice")]
        public decimal DiscountedPrice { get; set; }

        [JsonPropertyName("realDiscount")]
        public decimal RealDiscount { get; set; }

        [JsonPropertyName("hasDiscount")]
        public bool HasDiscount { get; set; }

        [JsonPropertyName("smallImagePaths")]
        public List<string> SmallImagePaths { get; set; } = new();

        [JsonPropertyName("largeImagePaths")]
        public List<string> LargeImagePaths { get; set; } = new();

        [JsonPropertyName("isActive")]
        public string IsActive { get; set; } = "false";

        [JsonPropertyName("lastUpdated")]
        public string LastUpdated { get; set; } = "";
    }
}
