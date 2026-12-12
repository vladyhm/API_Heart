namespace Mantarraya.Auth.Api.Models.RagMarVirtual;

/// <summary>Selects only the validation result for the field submitted in this capture.</summary>
public static class CompanyRegistrationCaptureError
{
    public static string? ForField(string field, string? codeErrorCode, string? nameErrorCode) => field switch
    {
        "name" => nameErrorCode,
        "code" => codeErrorCode,
        _ => null,
    };
}
