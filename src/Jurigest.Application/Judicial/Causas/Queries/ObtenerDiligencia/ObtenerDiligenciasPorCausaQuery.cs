using Jurigest.Application.Judicial;
using MediatR;

namespace Jurigest.Application.Judicial.Diligencias.Queries.ObtenerDiligenciasPorCausa;

public sealed record ObtenerDiligenciasPorCausaQuery(
    Guid CausaId,
    FiltroReceptores? Receptores = null)
    : IRequest<List<ObtenerDiligenciasPorCausaResponse>>;