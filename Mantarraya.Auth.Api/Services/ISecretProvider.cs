namespace Mantarraya.Auth.Api.Services
{
    public interface ISecretProvider
    {
        Task<string> GetSecretAsync(string secretName, CancellationToken cancellationToken = default);
    }
}
