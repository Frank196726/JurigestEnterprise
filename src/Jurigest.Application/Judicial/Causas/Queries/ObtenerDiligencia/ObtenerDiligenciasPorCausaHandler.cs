using Jurigest.Application.Abstractions.Persistence;
using MediatR;

namespace Jurigest.Application.Judicial.Diligencias.Queries.ObtenerDiligenciasPorCausa;

public sealed class ObtenerDiligenciasPorCausaHandler
    : IRequestHandler<
        ObtenerDiligenciasPorCausaQuery,
        List<ObtenerDiligenciasPorCausaResponse>>
{
    private readonly IDiligenciaRepository _repository;

    public ObtenerDiligenciasPorCausaHandler(
        IDiligenciaRepository repository)
    {
        _repository = repository;
    }

    public async Task<List<ObtenerDiligenciasPorCausaResponse>> Handle(
        ObtenerDiligenciasPorCausaQuery request,
        CancellationToken cancellationToken)
    {
        var diligencias = await _repository.GetByCausaIdAsync(
            request.CausaId,
            cancellationToken);

        // Un receptor solo ve las diligencias propias (o sin asignar) de la causa.
        if (request.Receptores is not null)
            diligencias = request.Receptores.FiltrarDiligencias(diligencias);

        return diligencias
            .Select(d => new ObtenerDiligenciasPorCausaResponse(
                d.Id,
                d.Descripcion,
                d.Estado,
                d.Tipo,
                d.Resultado,
                d.ResultadoDetalle,
                d.FechaCreacion,
                d.FechaProgramada,
                d.FechaRealizada,
                d.FechaGestion,
                d.ReceptorJudicial,
                d.Direccion,
                d.Comuna,
                d.Estampe)
            { DiligenciaRealizada = d.DiligenciaRealizada })
            .ToList();
    }
}