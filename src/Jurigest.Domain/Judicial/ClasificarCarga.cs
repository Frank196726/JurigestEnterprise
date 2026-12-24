namespace Jurigest.Domain.Judicial;

public sealed record CalidadNotificado(string Rut, string Calidad,
    string? Tipo = null, string? Representante = null, string? RutRepresentante = null, SeparacionCarga? Separacion = null)
{
    public static string? Canonico(string? rut)
    {
        if (string.IsNullOrWhiteSpace(rut)) return null;
        var r = rut.Trim();
        if (!r.Contains('-') && r.Length > 1) r = r.Insert(r.Length - 1, "-");
        return RutChileno.Normalizar(r);
    }
}
public sealed record ClasificarCarga(Guid TribunalId, string Rit, long VersionOrigen, int Revision, CalidadNotificado[] Personas)
{
    public const string AvalVinculado = "AvalVinculado";

    public static bool CoincideAval(SeparacionCarga separacion, string rut, string[] nombres)
    {
        if(nombres.Length!=1 || string.IsNullOrWhiteSpace(nombres[0]) ||
           SeparacionCarga.Requiere(nombres)) return false;
        try
        {
            var id=CalidadNotificado.Canonico(rut);
            if(id==null) return false;
            var coincidencias=separacion.Avales.Where(a=>CalidadNotificado.Canonico(a.Rut)==id).ToArray();
            return coincidencias.Length==1 && SeparacionCarga.Igual(coincidencias[0].Nombre,nombres[0]);
        }
        catch(ArgumentException){return false;}
    }

    public bool VinculoValido(CalidadNotificado persona,string[] nombres) =>
        persona.Calidad!=AvalVinculado || Personas.Any(p=>p.Calidad=="Principal" &&
            p.Separacion is {} sep && CoincideAval(sep,persona.Rut,nombres));

    public string? Validar(IEnumerable<string> esperados, bool permitirRutPendiente=false)
    {
        if (Personas is not { Length: > 0 } || Personas.Any(p => p is null ||
            p.Calidad is not ("Pendiente" or "Principal" or "Demandado" or "Aval" or AvalVinculado or "Otro")))
            return "Revisa la calidad de cada notificado.";
        var ruts = Personas.Select(p => p.Rut).ToHashSet();
        if (ruts.Count != Personas.Length || !ruts.SetEquals(esperados))
            return "La lista de notificados cambió o contiene duplicados.";
        var vinculados = new HashSet<string>();
        foreach(var p in Personas.Where(x=>x.Calidad==AvalVinculado))
        {
            try
            {
                var id=CalidadNotificado.Canonico(p.Rut);
                if(id==null || !vinculados.Add(id) || p.Separacion!=null || p.Tipo!=null ||
                   p.Representante!=null || p.RutRepresentante!=null ||
                   !Personas.Any(x=>x.Calidad=="Principal" && x.Separacion?.Avales is {} avales &&
                       avales.Count(a=>a!=null && CalidadNotificado.Canonico(a.Rut)==id)==1))
                    return "Revisa el vínculo con el aval de la separación.";
            }
            catch(ArgumentException){return "Revisa el RUT del aval vinculado.";}
        }
        if (Personas.Any(x=>x.Separacion!=null))
        {
            try
            {
                var identidades = new HashSet<string>();
                foreach (var x in Personas)
                {
                    if (x.Calidad==AvalVinculado) continue;
                    if (x.Separacion is not {} s)
                    {
                        if (!identidades.Add(CalidadNotificado.Canonico(x.Rut)!)) return "RUT duplicado.";
                        continue;
                    }
                    if (x.Calidad!="Principal" || x.Tipo is not ("Natural" or "Juridica") || x.Representante!=null || x.RutRepresentante!=null)
                        return "Selecciona el tipo del demandado principal en la separación.";
                    if (x.Tipo == "Natural" && s.Representante != null)
                        return "Una persona natural se registra sin representante legal.";
                    if (x.Tipo == "Juridica" && s.Representante == null)
                        return "La persona jurídica requiere representante legal.";
                    if (s.Validar(identidades,permitirRutPendiente) is string error) return error;
                }
            }
            catch (ArgumentException) { return "Revisa los RUT y sus dígitos verificadores."; }
        }
        var principales = Personas.Count(p => p.Calidad == "Principal");
        if (principales > 1) return "Solo puede existir un demandado principal por causa.";
        if (principales == 0 && Personas.Any(p => p.Calidad is "Aval" or "Demandado"))
            return "Selecciona un demandado principal antes de asignar otros demandados o avales.";
        foreach (var p in Personas)
        {
            if (p.Tipo is not (null or "Natural" or "Juridica"))
                return "Tipo de persona inválido.";
            if (p.Tipo != null && p.Calidad is not ("Principal" or "Demandado" or "Aval"))
                return "El tipo debe corresponder a una parte identificada.";
            if (p.Representante == null && p.RutRepresentante == null) continue;
            if (p.Tipo != "Juridica") return "La representación requiere una persona jurídica.";
            if (string.IsNullOrWhiteSpace(p.Representante) || p.Representante.Length > 200 ||
                string.IsNullOrWhiteSpace(p.RutRepresentante))
                return "Completa nombre y RUT del representante legal.";
            try
            {
                var rut = CalidadNotificado.Canonico(p.RutRepresentante);
                if (rut == CalidadNotificado.Canonico(p.Rut))
                    return "El representante debe ser distinto de la entidad representada.";
                if (Personas.Any(x => x.Tipo == "Juridica" && CalidadNotificado.Canonico(x.Rut) == rut))
                    return "Revisa el tipo de persona del representante.";
            }
            catch (ArgumentException) { return "Revisa el RUT y el dígito verificador del representante."; }
        }
        return null;
    }
}

public sealed record PersonaCarga(string Rut, string[] Nombres, string Calidad,
    string? Tipo = null, string? Representante = null, string? RutRepresentante = null, SeparacionCarga? Separacion = null);
public sealed record CasoCarga(Guid TribunalId, string Rit, string Tribunal, string[] Caratulas,
    long VersionOrigen, int Revision, bool Existente, bool CambioOrigen, PersonaCarga[] Personas, Guid? IncorporadaId=null, bool AccionRequerida=false)
{
    public static string Estado(CasoCarga c) => c.IncorporadaId.HasValue ? "Incorporada" :
        c.Personas.Any(p=>p.Separacion==null && SeparacionCarga.Requiere(p.Nombres)) ? "Requiere separación" :
        c.Personas.Any(p=>p.Separacion?.RutPendiente==true) ? "RUT pendiente" : c.Caratulas.Length!=1 || c.CambioOrigen || c.Existente || c.Personas.Any(p=>p.Separacion==null && p.Nombres.Length>1)
        ? "Revisar" : c.Personas.Any(p=>p.Calidad=="Pendiente") ? "Pendientes" : "Clasificados";

    public bool PuedePrevisualizar() => Revision > 0 && Estado(this) == "Clasificados";
}

public sealed record PendienteRol(string Rit, Guid TribunalId, string Tribunal, int Gestiones,
    string[] Faltantes, bool Clasificada);

public sealed record ClaveCarga(Guid TribunalId,string Rit,int Revision,long VersionOrigen);
public sealed record VistaCarga(ClaveCarga Clave,string Tribunal,string Caratula,int Personas,int Gestiones,
    int Ejecutadas,int Referencias,string? Bloqueo,Guid? CausaId=null,string? Encargos=null, GestionRevision[]? Revisar=null,
    EncargoOrigen[]? Vinculables=null,OpcionEncargo[]? Opciones=null);
public sealed record OpcionEncargo(Guid Id,string Nombre,int Codigo);
public sealed record EncargoOrigen(string Texto,int Cantidad,long UltimoId,OpcionEncargo? Destino);
public sealed record VincularCarga(ClaveCarga Clave,string Texto,long UltimoId,OpcionEncargo Destino);

public sealed record GestionRevision(long VersionId, long CorreccionId, string IdGestion, string Diligencia,
    DateTime? Encargo, DateTime? Ejecucion, string? Resultado)
{
    public string? Problema()
    {
        if (Encargo is null || Encargo == default(DateTime)) return "Falta la fecha de encargo.";
        if (Ejecucion < Encargo)
            return $"La ejecución es anterior al encargo por {(Encargo.Value.Date-Ejecucion.Value.Date).Days} día(s).";
        if (Ejecucion.HasValue && string.IsNullOrWhiteSpace(Resultado)) return "Falta el resultado de la ejecución.";
        if (!Ejecucion.HasValue && !string.IsNullOrWhiteSpace(Resultado)) return "Hay resultado sin fecha de ejecución.";
        return Resultado?.Length > 200 ? "El resultado supera los 200 caracteres." : null;
    }
}
public sealed record CorregirHistorial(ClaveCarga Clave, GestionRevision[] Gestiones);
public sealed record LoteCarga(Guid Ticket,VistaCarga[] Casos);
public sealed record ConfirmarCarga(Guid Ticket);
