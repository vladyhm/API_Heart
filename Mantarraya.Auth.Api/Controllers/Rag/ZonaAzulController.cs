using System.Text.RegularExpressions;
using Mantarraya.Auth.Api.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;

namespace Mantarraya.Auth.Api.Controllers.Rag;

public sealed record ZonaAzulContactoResponse(
    string Nombre, string Telefono, string Correo, string Direccion, string Whatsapp, string? FotoUrl);
public sealed record ZonaAzulError(string Error);

[ApiController]
[AllowAnonymous]
[Route("api/zona-azul/contactos")]
[ApiExplorerSettings(GroupName = "RAG-ZonaAzul")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class ZonaAzulController : ControllerBase
{
    private static readonly Regex CodigoPermitido = new("\\A[A-Za-z0-9_-]{1,128}\\z", RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));
    private readonly IZonaAzulRepository _repository;
    private readonly ILogger<ZonaAzulController> _logger;

    public ZonaAzulController(IZonaAzulRepository repository, ILogger<ZonaAzulController> logger)
    {
        _repository = repository;
        _logger = logger;
    }

    /// <summary>Consulta una tarjeta activa mediante el código programado en su enlace RFID/NFC.</summary>
    [HttpGet("{codigo}")]
    [ProducesResponseType(typeof(ZonaAzulContactoResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ZonaAzulError), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ZonaAzulError), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ZonaAzulError), StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> Obtener(string codigo, CancellationToken cancellationToken)
    {
        ProtegerRespuesta();
        if (!CodigoPermitido.IsMatch(codigo)) return BadRequest(new ZonaAzulError("Código de tarjeta no válido."));
        try
        {
            var usuario = await _repository.ObtenerAsync(codigo, false, cancellationToken);
            if (usuario is null) return NotFound(new ZonaAzulError("Tarjeta no encontrada."));
            var whatsapp = new string(usuario.Telefono.Where(c => c is >= '0' and <= '9').ToArray());
            var fotoUrl = usuario.TieneFotografia ? Url.Action(nameof(Fotografia), new { codigo }) : null;
            return Ok(new ZonaAzulContactoResponse(usuario.Nombre, usuario.Telefono, usuario.Correo, usuario.Direccion, whatsapp, fotoUrl));
        }
        catch (SqlException exception)
        {
            _logger.LogError("RAG-ZonaAzul consulta SQL falló. SqlNumber={SqlNumber}", exception.Number);
            return StatusCode(503, new ZonaAzulError("Servicio no disponible. Intenta más tarde."));
        }
    }

    /// <summary>Entrega la fotografía guardada en SQL Server para una tarjeta activa.</summary>
    [HttpGet("{codigo}/foto")]
    [ProducesResponseType(typeof(FileContentResult), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ZonaAzulError), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ZonaAzulError), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ZonaAzulError), StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> Fotografia(string codigo, CancellationToken cancellationToken)
    {
        ProtegerRespuesta();
        if (!CodigoPermitido.IsMatch(codigo)) return BadRequest(new ZonaAzulError("Código de tarjeta no válido."));
        try
        {
            var usuario = await _repository.ObtenerAsync(codigo, true, cancellationToken);
            if (usuario?.Fotografia is not { Length: > 0 } ||
                usuario.FotografiaTipo is not ("image/jpeg" or "image/png" or "image/webp"))
                return NotFound(new ZonaAzulError("Fotografía no encontrada."));
            return File(usuario.Fotografia, usuario.FotografiaTipo);
        }
        catch (SqlException exception)
        {
            _logger.LogError("RAG-ZonaAzul fotografía SQL falló. SqlNumber={SqlNumber}", exception.Number);
            return StatusCode(503, new ZonaAzulError("Servicio no disponible. Intenta más tarde."));
        }
    }

    private void ProtegerRespuesta()
    {
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        Response.Headers["Referrer-Policy"] = "no-referrer";
    }
}
