using Mantarraya.Auth.Api.Models.Turnno;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace Mantarraya.Auth.Api.Controllers.Rag;

[AttributeUsage(AttributeTargets.Method)]
public sealed class RegisterEmployeePhoneModelStateFilter : ActionFilterAttribute
{
    public RegisterEmployeePhoneModelStateFilter() => Order = -2001;

    public override void OnActionExecuting(ActionExecutingContext context)
    {
        var phoneTypeError = context.ModelState.Any(entry =>
            entry.Key.Equals("$.telefono", StringComparison.OrdinalIgnoreCase) &&
            entry.Value!.Errors.Any(error =>
                (error.ErrorMessage + error.Exception?.ToString()).Contains(EmployeePhoneJsonConverter.InvalidTypeMarker, StringComparison.Ordinal)));
        if (phoneTypeError)
            context.Result = new BadRequestObjectResult(new RegisterEmployeeResponse
            {
                ResultCode = 2, ResultMessage = "Telefono debe ser texto o null."
            });
    }
}
