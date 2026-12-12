using Mantarraya.Auth.Api.Models.RagMarVirtual;

namespace Mantarraya.Auth.Api.Services;

public interface IRagChatIntentClassifier
{
    bool IsConfigured { get; }
    Task<RagChatAgentResponse> ClassifyAsync(string question, CancellationToken cancellationToken);
}

public sealed class RagChatProviderException : Exception
{
    public RagChatProviderException(int statusCode, string code) : base(code) { StatusCode = statusCode; Code = code; }
    public int StatusCode { get; }
    public string Code { get; }
}
