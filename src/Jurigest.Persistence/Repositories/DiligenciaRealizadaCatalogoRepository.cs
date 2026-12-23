using Jurigest.Application.Abstractions.Persistence;
using Jurigest.Domain.Judicial.Catalogos;
using Jurigest.Persistence.Context;
using Microsoft.EntityFrameworkCore;

namespace Jurigest.Persistence.Repositories;

public sealed class DiligenciaRealizadaCatalogoRepository
    : IDiligenciaRealizadaCatalogoRepository
{
    private readonly JurigestDbContext _context;

    public DiligenciaRealizadaCatalogoRepository(
        JurigestDbContext context)
    {
        _context = context;
    }

    public async Task<List<DiligenciaRealizadaCatalogo>>
        GetActivosAsync(
            CancellationToken cancellationToken)
    {
        return await _context.DiligenciasRealizadas
            .AsNoTracking()
            .Where(x => x.Activo)
            .OrderBy(x => x.CodigoTipoDiligencia)
            .ThenBy(x => x.Nombre)
            .ToListAsync(cancellationToken);
    }

    public async Task<List<DiligenciaRealizadaCatalogo>>
        GetActivosPorTipoAsync(
            int codigoTipoDiligencia,
            CancellationToken cancellationToken)
    {
        if (codigoTipoDiligencia >= 105 && codigoTipoDiligencia <= 112)
            codigoTipoDiligencia = 112;
        return await _context.DiligenciasRealizadas
            .AsNoTracking()
            .Where(x => x.Activo &&
                ((codigoTipoDiligencia == 112 && x.CodigoTipoDiligencia == 112 && x.Nombre == "Búsqueda") ||
                 (codigoTipoDiligencia != 112 && x.CodigoTipoDiligencia == codigoTipoDiligencia) ||
                 ((codigoTipoDiligencia == 1 || codigoTipoDiligencia == (int)Jurigest.Domain.Judicial.Enums.TipoDiligencia.NuevoDomicilio) && x.CodigoTipoDiligencia == 112 && x.Nombre == "Búsqueda")))
            .OrderBy(x => x.Nombre)
            .ToListAsync(cancellationToken);
    }

    public async Task<DiligenciaRealizadaCatalogo?>
        GetByIdAsync(
            Guid id,
            CancellationToken cancellationToken)
    {
        return await _context.DiligenciasRealizadas
            .AsNoTracking()
            .FirstOrDefaultAsync(
                x => x.Id == id,
                cancellationToken);
    }

    public async Task<bool> ExisteNombreAsync(
        string nombre,
        int codigoTipoDiligencia,
        CancellationToken cancellationToken)
    {
        var normalizado =
            nombre.Trim();

        return await _context.DiligenciasRealizadas
            .AnyAsync(
                x =>
                    x.Nombre == normalizado &&
                    x.CodigoTipoDiligencia ==
                        codigoTipoDiligencia,
                cancellationToken);
    }

    public async Task AddAsync(
        DiligenciaRealizadaCatalogo diligencia,
        CancellationToken cancellationToken)
    {
        await _context.DiligenciasRealizadas.AddAsync(
            diligencia,
            cancellationToken);

        await _context.SaveChangesAsync(
            cancellationToken);
    }
}
