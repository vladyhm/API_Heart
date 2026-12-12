using Mantarraya.Auth.Api.Models.Vision;
using Microsoft.AspNetCore.Http;

namespace Mantarraya.Auth.Api.Services
{
    public interface IVisionService
    {
        Task<IdentifyPartResponse> IdentifyPartAsync(IFormFile image, CancellationToken cancellationToken = default);
    }
}
