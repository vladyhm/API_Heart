using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Http;

namespace Mantarraya.Auth.Api.Models.Vision
{
    public class IdentifyPartRequest
    {
        [Required]
        public IFormFile? Image { get; set; }
    }
}
