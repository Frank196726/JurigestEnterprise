namespace Jurigest.Domain.Judicial;

public sealed record DetalleMigracion(string IdGestion, int Fila, string Diligencia,
    DateTime? Encargo, DateTime? Ejecucion, string? Resultado, bool Incorporada)
{
    public bool SinResultado() => string.IsNullOrWhiteSpace(Resultado);
    public bool FechaInvalida() => !Encargo.HasValue || Ejecucion < Encargo || (!Ejecucion.HasValue && !SinResultado());
}

public sealed record GrupoMigracion(Guid? TribunalId, string? Rit, string Tribunal, string Estado,
    Guid? CausaId, bool PuedeAbrir, bool PuedeRevisar, bool RutPendiente, string? Motivo,
    DetalleMigracion[] Gestiones)
{
    public bool Identificada() => TribunalId.HasValue && !string.IsNullOrWhiteSpace(Rit);
    public bool Completa() => CausaId.HasValue && Gestiones.All(g=>g.Incorporada);
    public bool Lista() => Estado=="Lista para incorporar";
    public bool Pendiente() => Estado=="Pendiente de clasificación";
}
