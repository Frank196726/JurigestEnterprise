using Jurigest.Application.Abstractions.Persistence;
using Jurigest.Domain.Seguridad.Entities;
using Jurigest.Persistence.Context;
using Microsoft.EntityFrameworkCore;

namespace Jurigest.Persistence.Repositories;

public sealed class SesionUsuarioRepository
    : ISesionUsuarioRepository
{
    private readonly JurigestDbContext _context;

    public SesionUsuarioRepository(
        JurigestDbContext context)
    {
        _context = context;
    }

    public async Task AddAsync(
        SesionUsuario sesion,
        CancellationToken cancellationToken)
    {
        await _context.SesionesUsuario.AddAsync(
            sesion,
            cancellationToken);

        await _context.SaveChangesAsync(cancellationToken);
    }

    public async Task<SesionUsuario?>
        GetByRefreshTokenHashAsync(
            string refreshTokenHash,
            CancellationToken cancellationToken)
    {
        return await _context.SesionesUsuario
            .FirstOrDefaultAsync(
                sesion =>
                    sesion.RefreshTokenHash ==
                    refreshTokenHash,
                cancellationToken);
    }

    public async Task<SesionUsuario?> GetByIdAsync(
        Guid id,
        CancellationToken cancellationToken)
    {
        return await _context.SesionesUsuario
            .FirstOrDefaultAsync(
                sesion => sesion.Id == id,
                cancellationToken);
    }

    public async Task<List<SesionUsuario>>
        GetActiveByUsuarioIdAsync(
            Guid usuarioId,
            DateTime fechaUtc,
            CancellationToken cancellationToken)
    {
        return await _context.SesionesUsuario
            .AsNoTracking()
            .Where(sesion =>
                sesion.UsuarioId == usuarioId &&
                sesion.RevocadaUtc == null &&
                sesion.ExpiraUtc > fechaUtc)
            .OrderByDescending(
                sesion => sesion.FechaCreacionUtc)
            .ToListAsync(cancellationToken);
    }

    public async Task UpdateAsync(
        SesionUsuario sesion,
        CancellationToken cancellationToken)
    {
        _context.SesionesUsuario.Update(sesion);

        await _context.SaveChangesAsync(cancellationToken);
    }

    public async Task RotateAsync(
        SesionUsuario sesionAnterior,
        SesionUsuario sesionNueva,
        CancellationToken cancellationToken)
    {
        // Primero se revoca la sesión anterior (protegida por el token de concurrencia)
        // y solo si eso tuvo éxito se crea la nueva. Así ningún proveedor deja una
        // sesión nueva huérfana cuando otra solicitud ganó la carrera.
        await using var transaccion =
            _context.Database.IsRelational()
                ? await _context.Database.BeginTransactionAsync(cancellationToken)
                : null;

        _context.SesionesUsuario.Update(
            sesionAnterior);

        try
        {
            await _context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException ex)
        {
            // Otra solicitud ya usó este refresh token: la rotación no se aplica.
            foreach (var entrada in ex.Entries)
                entrada.State = EntityState.Detached;

            throw new InvalidOperationException(
                "El refresh token ya fue utilizado.", ex);
        }

        await _context.SesionesUsuario.AddAsync(
            sesionNueva,
            cancellationToken);

        await _context.SaveChangesAsync(cancellationToken);

        if (transaccion is not null)
            await transaccion.CommitAsync(cancellationToken);
    }

    public async Task RevokeAllActiveAsync(
        Guid usuarioId,
        DateTime fechaUtc,
        CancellationToken cancellationToken)
    {
        await RevocarAsync(
            sesion =>
                sesion.UsuarioId == usuarioId &&
                sesion.RevocadaUtc == null,
            fechaUtc,
            cancellationToken);
    }

    public async Task<int> RevokeAllExceptAsync(
        Guid usuarioId,
        Guid sesionActualId,
        DateTime fechaUtc,
        CancellationToken cancellationToken)
    {
        return await RevocarAsync(
            sesion =>
                sesion.UsuarioId == usuarioId &&
                sesion.Id != sesionActualId &&
                sesion.RevocadaUtc == null,
            fechaUtc,
            cancellationToken);
    }

    // Revoca las sesiones activas que cumplen el filtro. Si otra solicitud cambia
    // alguna al mismo tiempo (por ejemplo, una renovación), se vuelve a consultar.
    private async Task<int> RevocarAsync(
        System.Linq.Expressions.Expression<Func<SesionUsuario, bool>> filtro,
        DateTime fechaUtc,
        CancellationToken cancellationToken)
    {
        const int maximoIntentos = 3;

        for (var intento = 1; ; intento++)
        {
            var sesiones = await _context.SesionesUsuario
                .Where(filtro)
                .ToListAsync(cancellationToken);

            foreach (var sesion in sesiones)
            {
                sesion.Revocar(fechaUtc);
            }

            try
            {
                await _context.SaveChangesAsync(cancellationToken);

                return sesiones.Count;
            }
            catch (DbUpdateConcurrencyException ex)
                when (intento < maximoIntentos)
            {
                foreach (var entrada in ex.Entries)
                    entrada.State = EntityState.Detached;
            }
        }
    }
}