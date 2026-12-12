namespace Mantarraya.Auth.Api.Services;

/// <summary>Comparte una comprobación exitosa por solicitud; los errores permiten reintentar.</summary>
public sealed class InventoryContainerValidationGate
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private int _validated;

    public async Task EnsureAsync(Func<CancellationToken, Task> validate, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (Volatile.Read(ref _validated) == 1) return;
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (_validated == 1) return;
            await validate(cancellationToken);
            Volatile.Write(ref _validated, 1);
        }
        finally
        {
            _gate.Release();
        }
    }
}
