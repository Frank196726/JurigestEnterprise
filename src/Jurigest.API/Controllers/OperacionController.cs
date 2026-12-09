using Jurigest.Persistence.Context;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;
using System.Text.Json;

namespace Jurigest.API.Controllers;

[ApiController]
[Route("api/operacion")]
[Authorize(Policy = "Administracion")]
public sealed class OperacionController(JurigestDbContext db) : ControllerBase
{
    [HttpGet("respaldo-judicial")]
    public async Task<IActionResult> DescargarRespaldo(
        [FromServices] Jurigest.Application.Abstractions.Persistence.IAuditoriaSeguridadRepository auditoria,
        CancellationToken cancellationToken)
    {
        // Exportación parcial de datos judiciales: NO reemplaza el respaldo de la base de
        // datos ni la copia de App_Data/Documentos (ver deploy/linux/respaldo.sh).
        var respaldo = new
        {
            version = 1,
            generadoEnUtc = DateTime.UtcNow,
            alcance = "exportacion-parcial",
            advertencia = "No es un respaldo completo: no incluye usuarios, recibos, demandados, avales, vehículos, catálogos, auditoría ni los archivos físicos de documentos.",
            causas = await db.Causas.AsNoTracking().ToListAsync(cancellationToken),
            diligencias = await db.Diligencias.AsNoTracking().ToListAsync(cancellationToken),
            resoluciones = await db.Resoluciones.AsNoTracking().ToListAsync(cancellationToken),
            documentos = await db.Documentos.AsNoTracking().ToListAsync(cancellationToken)
        };
        var contenido = JsonSerializer.SerializeToUtf8Bytes(respaldo, new JsonSerializerOptions { WriteIndented = true });

        // Descarga de datos personales de todo el sistema: queda registrada quién y desde dónde.
        if (Guid.TryParse(User.FindFirst(ClaimTypes.NameIdentifier)?.Value ?? User.FindFirst("sub")?.Value, out var actorId))
        {
            await auditoria.AddAsync(new Jurigest.Domain.Seguridad.Entities.AuditoriaSeguridad(
                Guid.NewGuid(), actorId, "ExportacionJudicialDescargada", actorId,
                "Se descargó la exportación parcial de datos judiciales (causas, diligencias, resoluciones y documentos).",
                HttpContext.Connection.RemoteIpAddress?.ToString()), cancellationToken);
        }

        return File(contenido, "application/json", $"jurigest-exportacion-judicial-{DateTime.UtcNow:yyyyMMdd-HHmmss}.json");
    }
}
