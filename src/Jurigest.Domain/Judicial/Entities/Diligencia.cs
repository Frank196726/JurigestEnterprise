using Jurigest.Domain.Judicial.Enums;
using Jurigest.Domain.Kernel.Common;

namespace Jurigest.Domain.Judicial.Entities;

public sealed class Diligencia : Entity<Guid>
{
    private Diligencia()
    {
    }

    public Diligencia(
        Guid id,
        Guid causaId,
        string descripcion)
        : base(id)
    {
        if (string.IsNullOrWhiteSpace(descripcion))
            throw new ArgumentException(
                "La descripción es obligatoria.",
                nameof(descripcion));

        CausaId = causaId;
        Descripcion = descripcion.Trim();

        Tipo = TipoDiligencia.Otro;
        Estado = EstadoDiligencia.Pendiente;

        FechaCreacion = DateTime.UtcNow;
    }

    public Guid CausaId { get; private set; }

    public string Descripcion { get; private set; } = string.Empty;

    public TipoDiligencia Tipo { get; private set; }

    public EstadoDiligencia Estado { get; private set; }

    public ResultadoDiligencia Resultado { get; private set; }
            = ResultadoDiligencia.SinResultado;

    public string? ResultadoDetalle { get; private set; }

    public Guid? DiligenciaRealizadaId { get; private set; }

    public string? DiligenciaRealizada { get; private set; }

    public string? Estampe { get; private set; }

    public DateTime? FechaGestion { get; private set; }

    public DateTime FechaCreacion { get; private set; }

    public DateTime? FechaProgramada { get; private set; }

    public DateTime? FechaRealizada { get; private set; }

    public string? ReceptorJudicial { get; private set; }

    /// <summary>
    /// Receptor del catálogo que corresponde a <see cref="ReceptorJudicial"/>. Lo resuelve la
    /// persistencia al guardar; es null si el nombre no está en el catálogo (texto libre).
    /// El nombre se conserva como dato histórico de la gestión.
    /// </summary>
    public Guid? ReceptorJudicialId { get; private set; }

    public string? Direccion { get; private set; }

    public string? Comuna { get; private set; }

    public string? Observaciones { get; private set; }

    public decimal? Latitud { get; private set; }

    public decimal? Longitud { get; private set; }

    public void ActualizarDatos(
        string descripcion,
        TipoDiligencia tipo,
        DateTime? fechaProgramada,
        string? receptorJudicial,
        string? direccion,
        string? comuna,
        string? observaciones)
    {
        if (Estado != EstadoDiligencia.Pendiente)
            throw new InvalidOperationException(
                "Solo se puede modificar una diligencia pendiente.");

        if (string.IsNullOrWhiteSpace(descripcion))
            throw new ArgumentException(
                "La descripción es obligatoria.",
                nameof(descripcion));

        if (descripcion.Trim().Length > 500)
            throw new ArgumentException(
                "La descripción no puede superar 500 caracteres.",
                nameof(descripcion));

        var tieneDireccion = !string.IsNullOrWhiteSpace(direccion);
        var tieneComuna = !string.IsNullOrWhiteSpace(comuna);

        if (tieneDireccion != tieneComuna)
            throw new ArgumentException(
                "Debe indicar dirección y comuna, o dejar ambos campos vacíos.");

        Descripcion = descripcion.Trim();
        Tipo = tipo;
        FechaProgramada = fechaProgramada;
        CambiarReceptorJudicial(string.IsNullOrWhiteSpace(receptorJudicial)
            ? null
            : receptorJudicial.Trim());
        Direccion = tieneDireccion ? direccion!.Trim() : null;
        Comuna = tieneComuna ? comuna!.Trim() : null;
        Observaciones = string.IsNullOrWhiteSpace(observaciones)
            ? null
            : observaciones.Trim();
    }

    // Solo el agregado Causa autoriza esta corrección, sin alterar el resultado ni el estado.
    internal void CorregirEncargo(string descripcion, TipoDiligencia tipo, DateTime? fechaProgramada)
    {
        if (string.IsNullOrWhiteSpace(descripcion) || descripcion.Trim().Length > 500)
            throw new ArgumentException("La diligencia encargada es obligatoria y admite hasta 500 caracteres.");
        if ((int)tipo <= 0)
            throw new ArgumentException("El tipo de diligencia no es válido.");
        if (!fechaProgramada.HasValue || fechaProgramada.Value == default)
            throw new ArgumentException("La fecha programada es obligatoria.");
        Descripcion = descripcion.Trim();
        Tipo = tipo;
        FechaProgramada = fechaProgramada;
    }

    public void Programar(DateTime fecha)
    {
        if (Estado != EstadoDiligencia.Pendiente &&
            Estado != EstadoDiligencia.EnProceso)
        {
            throw new InvalidOperationException(
                "Solo se puede programar una diligencia pendiente o en proceso.");
        }

        FechaProgramada = fecha;
    }

    public void CambiarTipo(TipoDiligencia tipo)
    {
        if (Estado == EstadoDiligencia.Completada ||
            Estado == EstadoDiligencia.Cancelada)
        {
            throw new InvalidOperationException(
                "No se puede cambiar el tipo de una diligencia finalizada o cancelada.");
        }

        Tipo = tipo;
    }

    public void AsignarReceptor(string receptor)
    {
        if (string.IsNullOrWhiteSpace(receptor))
            throw new ArgumentException(
                "El receptor judicial es obligatorio.",
                nameof(receptor));

        if (Estado == EstadoDiligencia.Completada ||
            Estado == EstadoDiligencia.Cancelada)
        {
            throw new InvalidOperationException(
                "No se puede cambiar el receptor de una diligencia finalizada o cancelada.");
        }

        CambiarReceptorJudicial(receptor.Trim());
    }

    // Al cambiar el nombre, el Id anterior deja de ser válido; la persistencia lo vuelve a
    // resolver al guardar y, mientras tanto, la visibilidad se decide por el nombre.
    private void CambiarReceptorJudicial(string? receptor)
    {
        if (ReceptorJudicial == receptor) return;
        ReceptorJudicial = receptor;
        ReceptorJudicialId = null;
    }

    public void AsignarUbicacion(
        string direccion,
        string comuna)
    {
        if (string.IsNullOrWhiteSpace(direccion))
            throw new ArgumentException(
                "La dirección es obligatoria.",
                nameof(direccion));

        if (string.IsNullOrWhiteSpace(comuna))
            throw new ArgumentException(
                "La comuna es obligatoria.",
                nameof(comuna));

        Direccion = direccion.Trim();
        Comuna = comuna.Trim();
    }

    public void RegistrarCoordenadas(
        decimal latitud,
        decimal longitud)
    {
        if (latitud < -90 || latitud > 90)
            throw new ArgumentOutOfRangeException(
                nameof(latitud),
                "La latitud debe estar entre -90 y 90.");

        if (longitud < -180 || longitud > 180)
            throw new ArgumentOutOfRangeException(
                nameof(longitud),
                "La longitud debe estar entre -180 y 180.");

        Latitud = latitud;
        Longitud = longitud;
    }

    public void AgregarObservacion(string observacion)
    {
        if (string.IsNullOrWhiteSpace(observacion))
            throw new ArgumentException(
                "La observación es obligatoria.",
                nameof(observacion));

        Observaciones = observacion.Trim();
    }

    public void Completar()
    {
        if (Estado != EstadoDiligencia.EnProceso)
        {
            throw new InvalidOperationException(
                "Solo se puede completar una diligencia que esté en proceso.");
        }

        Estado = EstadoDiligencia.Completada;
        FechaRealizada = DateTime.UtcNow;
    }

    public void Iniciar()
    {
        if (Estado != EstadoDiligencia.Pendiente)
        {
            throw new InvalidOperationException(
                "Solo se puede iniciar una diligencia pendiente.");
        }

        Estado = EstadoDiligencia.EnProceso;
    }

    public void Suspender()
    {
        if (Estado != EstadoDiligencia.EnProceso)
        {
            throw new InvalidOperationException(
                "Solo se puede suspender una diligencia que esté en proceso.");
        }

        Estado = EstadoDiligencia.Suspendida;
    }

    public void Rechazar()
    {
        if (Estado == EstadoDiligencia.Completada ||
            Estado == EstadoDiligencia.Cancelada)
        {
            throw new InvalidOperationException(
                "No se puede rechazar una diligencia finalizada o cancelada.");
        }

        Estado = EstadoDiligencia.Rechazada;
    }

    // El expediente de origen solo informa fechas y texto, sin estampe ni monto.
    public void CargarHistoria(DateTime encargo, DateTime? ejecucion, string? detalle)
    {
        if (Estado != EstadoDiligencia.Pendiente || FechaGestion.HasValue || encargo == default ||
            ejecucion < encargo || detalle?.Length > 200 ||
            ejecucion.HasValue != !string.IsNullOrWhiteSpace(detalle))
            throw new ArgumentException("Revisa las fechas y el resultado del historial.");
        FechaCreacion = encargo;
        if (ejecucion is null) return;
        FechaRealizada = FechaGestion = ejecucion;
        Estado = EstadoDiligencia.Completada;
        DiligenciaRealizada = ResultadoDetalle = detalle!.Trim();
        var texto = detalle.Trim().ToUpperInvariant().Replace('Ú','U');
        Resultado = texto.StartsWith("BUSQUEDA NEGATIVA") ? ResultadoDiligencia.Negativa
            : texto.StartsWith("BUSQUEDA POSITIVA") || texto == "DEMANDA EJECUTIVA ART. 44"
                ? ResultadoDiligencia.Positiva : ResultadoDiligencia.SinResultado;
    }

    public void RegistrarResultado(
        Guid diligenciaRealizadaId,
        string diligenciaRealizada,
        ResultadoDiligencia resultado,
        string? resultadoDetalle,
        string estampe,
        DateTime fechaGestion)
    {

        if (diligenciaRealizadaId == Guid.Empty)
        {
            throw new ArgumentException(
                "Debe indicar la diligencia realizada.",
                nameof(diligenciaRealizadaId));
        }

        if (string.IsNullOrWhiteSpace(diligenciaRealizada))
        {
            throw new ArgumentException(
                "El nombre de la diligencia realizada es obligatorio.",
                nameof(diligenciaRealizada));
        }

        if (diligenciaRealizada.Trim().Length > 200)
        {
            throw new ArgumentException(
                "El nombre de la diligencia realizada no puede superar 200 caracteres.",
                nameof(diligenciaRealizada));
        }

        if (resultado == ResultadoDiligencia.SinResultado)
        {
            throw new ArgumentException(
                "Debe indicar la clasificación del resultado de la diligencia.",
                nameof(resultado));
        }

        if (resultadoDetalle?.Trim().Length > 500)
        {
            throw new ArgumentException(
                "El resultado de la diligencia no puede superar 500 caracteres.",
                nameof(resultadoDetalle));
        }

        if (string.IsNullOrWhiteSpace(estampe))
        {
            throw new ArgumentException(
                "El estampe de la diligencia es obligatorio.",
                nameof(estampe));
        }

        if (fechaGestion == default)
        {
            throw new ArgumentException(
                "La fecha de gestión es obligatoria.",
                nameof(fechaGestion));
        }

        if (Estado == EstadoDiligencia.Cancelada)
        {
            throw new InvalidOperationException(
                "No se puede registrar resultado en una diligencia cancelada.");
        }

        DiligenciaRealizadaId =
            diligenciaRealizadaId;

        DiligenciaRealizada =
            diligenciaRealizada.Trim();

        Resultado = resultado;

        ResultadoDetalle = string.IsNullOrWhiteSpace(resultadoDetalle)
            ? null
            : resultadoDetalle.Trim();

        Estampe = estampe.Trim();

        FechaGestion = fechaGestion;

        Estado = EstadoDiligencia.Completada;
    }
}
