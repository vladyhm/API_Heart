using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace Mantarraya.Auth.Api.Controllers.Rag;

// Reject total multipart overhead before model binding; RequestSizeLimit also bounds streamed requests.
public sealed class OcrMultipartSizeLimitAttribute : Attribute, IAsyncResourceFilter
{
    public async Task OnResourceExecutionAsync(ResourceExecutingContext context, ResourceExecutionDelegate next)
    {
        if (context.HttpContext.Request.ContentLength > 10 * 1024 * 1024)
        {
            context.Result = new StatusCodeResult(StatusCodes.Status413PayloadTooLarge);
            return;
        }
        await next();
    }
}
