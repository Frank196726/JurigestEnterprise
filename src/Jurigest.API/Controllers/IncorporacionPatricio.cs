using System.Text.Json;
using System.Text.RegularExpressions;
using Jurigest.Domain.Judicial;
using Jurigest.Domain.Judicial.Entities;
using Jurigest.Domain.Judicial.Enums;
using Jurigest.Persistence.Context;
using Microsoft.EntityFrameworkCore;

namespace Jurigest.API.Controllers;

internal sealed class IncorporacionPatricio(JurigestDbContext db)
{
    internal static readonly Guid Receptor = Guid.Parse("F8A1A3F3-40DE-4754-AC57-1DFC11686E8E");
    internal record Origen(Guid TribunalId,string Rit,string Tribunal,Guid? TipoCausaId,string Caratula,
        string Rut,string NombreNotificado,int RutValido,string IdGestion,long VersionId,long CorreccionId,
        DateTime? FechaEncargo,DateTime? FechaEjecucion,string Diligencia,string? Resultado,
        string? Direccion,string? Comuna,string? NumeroRecibo,int Revision,long VersionOrigen,string Decisiones);
    internal record Enlace(Guid TribunalId,string Rit,Guid CausaId,string IdGestion);
    internal record Trabajo(VistaCarga Vista,Causa? Causa,Origen[] Datos);
    internal static Task<List<Enlace>> Vinculos(JurigestDbContext db,CancellationToken ct) =>
        db.Database.SqlQueryRaw<Enlace>("SELECT TribunalId,Rit,CausaId,IdGestion FROM dbo.JurigestVinculoHistorico").ToListAsync(ct);

    static string Normalizar(string nombre) => nombre.Trim().ToUpperInvariant().Replace("Ó","O").Replace("Í","I");
    static string Nombre(string texto) => Regex.Split(texto.Trim(),
        @"(?i)\s+(?:en calidad de\s+.+|deudor principal|demandado principal)$")[0].Trim();
    static string Rol(string texto) => Regex.Replace(IdentificacionCausa.NormalizarRol(texto),@"-20(\d\d)$","-$1");

    internal const string Historial = """
        FROM dbo.CargaPatricioGestiones g
        OUTER APPLY (SELECT TOP (1) Id,Encargo,Ejecucion,Resultado FROM dbo.JurigestCorreccionesCarga a
                     WHERE a.VersionId=g.VersionId AND a.TribunalId=g.TribunalId AND a.Rit=g.Rit ORDER BY Id DESC) a
        CROSS APPLY (SELECT ISNULL(a.Id,CAST(0 AS bigint)) CorreccionId,
            CAST(ISNULL(a.Encargo,g.FechaEncargo) AS datetime2) FechaEncargo,
            CAST(CASE WHEN a.Id IS NULL THEN g.FechaEjecucion ELSE a.Ejecucion END AS datetime2) FechaEjecucion,
            CASE WHEN a.Id IS NULL THEN g.Resultado ELSE a.Resultado END Resultado) v
        """;
    private record Control(Guid TribunalId,string Rit,DateTime? FechaEncargo,DateTime? FechaEjecucion,string? Resultado);
    public async Task<HashSet<(Guid,string)>> Observaciones(CancellationToken ct)
    {
        var filas=await db.Database.SqlQueryRaw<Control>(
            "SELECT g.TribunalId,g.Rit,v.FechaEncargo,v.FechaEjecucion,v.Resultado " + Historial +
            " WHERE g.TribunalId IS NOT NULL AND g.Rit IS NOT NULL").ToListAsync(ct);
        return filas.Where(f=>new GestionRevision(0,0,"","",f.FechaEncargo,f.FechaEjecucion,f.Resultado).Problema()!=null)
            .Select(f=>(f.TribunalId,f.Rit)).ToHashSet();
    }

    private sealed record EnlaceEncargo(long Id,Guid TribunalId,string Rit,long VersionOrigen,string Texto,Guid EncargoId,string Nombre,int Codigo);

    public async Task<Trabajo[]> Preparar(ClaveCarga[] claves,CancellationToken ct)
    {
        var receptor=await db.ReceptoresJudiciales.AsNoTracking().SingleOrDefaultAsync(x=>x.Id==Receptor && x.Activo,ct)
            ?? throw new InvalidOperationException("Receptor inactivo.");
        var tipos=await db.TiposDiligencia.AsNoTracking().Where(x=>x.Activo).Select(x=>x.CodigoSistema).ToListAsync(ct);
        var encargos=await db.DiligenciasEncargadas.AsNoTracking().Where(x=>x.Activo).ToListAsync(ct);
        var activos=encargos.Where(x=>x.CodigoTipoDiligencia is >0 and not 99 && tipos.Contains(x.CodigoTipoDiligencia))
            .Select(x=>new OpcionEncargo(x.Id,x.Nombre,x.CodigoTipoDiligencia!.Value)).OrderBy(x=>x.Nombre).ThenBy(x=>x.Id).ToArray();
        var enlaces=(await db.Database.SqlQueryRaw<EnlaceEncargo>(
            "SELECT Id,TribunalId,Rit,VersionOrigen,Texto,EncargoId,Nombre,Codigo FROM dbo.JurigestVinculosEncargo").ToListAsync(ct))
            .ToLookup(e=>(e.TribunalId,e.Rit,e.VersionOrigen,Normalizar(e.Texto)));
        var codigos=activos.GroupBy(x=>Normalizar(x.Nombre)).Where(x=>x.Count()==1).ToDictionary(x=>x.Key,x=>x.First().Codigo);
        foreach(var alias in new[]{("NOTIFICACION DE DEMANDA","NOTIFICACION DEMANDA"),
            ("EMBARGO VEHICULO","EMBARGO DE VEHICULO"),("NOTIFICACION ART. 44","NOT. ART. 44")})
            if(codigos.TryGetValue(alias.Item1,out var codigo)) codigos.TryAdd(alias.Item2,codigo);
        var origen=await db.Database.SqlQueryRaw<Origen>("""
            SELECT g.TribunalId,g.Rit,g.Tribunal,g.TipoCausaId,g.Caratula,g.Rut,g.NombreNotificado,
                   g.RutValido,g.IdGestion,g.VersionId,v.CorreccionId,v.FechaEncargo,
                   v.FechaEjecucion,g.Diligencia,v.Resultado,
                   g.Direccion,g.Comuna,g.NumeroRecibo,h.Revision,h.VersionOrigen,h.Decisiones
            """ + " " + Historial + " " + """
            CROSS APPLY (SELECT TOP (1) Revision,VersionOrigen,Decisiones FROM dbo.CargaPatricioClasificacion c
                         WHERE c.TribunalId=g.TribunalId AND c.Rit=g.Rit ORDER BY Revision DESC) h
            """).ToListAsync(ct);
        var grupos=origen.OrderBy(x=>x.IdGestion).ToLookup(x=>(x.TribunalId,x.Rit));
        var previos=await Vinculos(db,ct);
        var idsPrevios=previos.Select(x=>x.IdGestion).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var existentes=await db.Causas.AsNoTracking().Select(x=>new{x.Rit,x.Tribunal}).ToArrayAsync(ct);
        var lote=new List<Trabajo>();
        foreach(var k in claves)
        {
            var filas=grupos[(k.TribunalId,k.Rit)].ToArray();
            var g=filas.FirstOrDefault();
            var resumen=new VistaCarga(k,g?.Tribunal??"",g?.Caratula??"",filas.Select(x=>x.Rut).Distinct().Count(),
                filas.Length,filas.Count(x=>x.FechaEjecucion.HasValue),filas.Count(x=>x.NumeroRecibo!=null),null);
            try
            {
                if(g==null || g.Revision!=k.Revision || g.VersionOrigen!=k.VersionOrigen || filas.Max(x=>x.VersionId)!=k.VersionOrigen)
                    throw new ArgumentException("Actualiza la clasificación de origen.");
                if(previos.Any(x=>x.TribunalId==k.TribunalId && x.Rit==k.Rit) || filas.Any(y=>idsPrevios.Contains(y.IdGestion)) ||
                    existentes.Any(x=>Rol(x.Rit)==k.Rit && IdentificacionCausa.MismoTribunal(x.Tribunal,g.Tribunal)))
                    throw new ArgumentException("Ya existe una causa o gestión vinculada.");
                var revision=filas.Select(f=>new GestionRevision(f.VersionId,f.CorreccionId,f.IdGestion,
                    f.Diligencia,f.FechaEncargo,f.FechaEjecucion,f.Resultado)).ToArray();
                if (revision.Any(r=>r.Problema()!=null))
                {
                    lote.Add(new(resumen with {Bloqueo="Revisa las fechas y el resultado del historial.",Revisar=revision},null,filas));
                    continue;
                }
                var personas=JsonSerializer.Deserialize<CalidadNotificado[]>(g.Decisiones)!;
                var locales=new Dictionary<string,int>(codigos);
                var pendientes=new List<EncargoOrigen>();
                foreach(var grupo in filas.GroupBy(f=>Normalizar(f.Diligencia)))
                {
                    var previo=enlaces[(k.TribunalId,k.Rit,k.VersionOrigen,grupo.Key)].MaxBy(e=>e.Id);
                    if(previo==null && locales.ContainsKey(grupo.Key)) continue;
                    var destino=previo==null ? null : activos.SingleOrDefault(a=>a.Id==previo.EncargoId &&
                        a.Codigo==previo.Codigo && a.Nombre==previo.Nombre);
                    pendientes.Add(new(grupo.First().Diligencia,grupo.Count(),previo?.Id??0,destino));
                    if(destino!=null) locales[grupo.Key]=destino.Codigo;
                }
                if(pendientes.Count>0)
                    resumen=resumen with {Vinculables=pendientes.ToArray(),Opciones=activos};
                if(pendientes.FirstOrDefault(p=>p.Destino==null) is {} falta)
                    throw new ArgumentException($"Falta vincular el encargo «{falta.Texto}» al catálogo activo.");
                var caso=Construir(k,filas,personas,locales,receptor.Nombre);
                resumen=resumen with {Personas=personas.Count(p=>p.Calidad!=ClasificarCarga.AvalVinculado)+personas.Sum(p=>p.Separacion?.Avales.Length??0),Encargos=string.Join(" · ",filas.GroupBy(x=>x.Diligencia)
                    .Select(x=>$"{x.Key} (tipo {locales[Normalizar(x.Key)]}) × {x.Count()}"))};
                lote.Add(new(resumen,caso,filas));
            }
            catch(Exception ex) when(ex is ArgumentException or InvalidOperationException)
            {
                lote.Add(new(resumen with {Bloqueo=ex.Message},null,filas));
            }
        }
        return lote.ToArray();
    }

    internal static Causa Construir(ClaveCarga k,Origen[] filas,CalidadNotificado[] personas,
        Dictionary<string,int> codigos,string receptor)
    {
        var g=filas.First();
        if(g.TipoCausaId==null || !Regex.IsMatch(k.Rit,@"^[CE]-\d+-\d{2}$") ||
            filas.Any(x=>x.RutValido!=1 || !x.FechaEncargo.HasValue || !string.Equals(x.Caratula,g.Caratula,StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException("Revisa carátula, nombres, RUT, fechas y tipo de causa.");
        var solicitud=new ClasificarCarga(k.TribunalId,k.Rit,k.VersionOrigen,k.Revision,personas);
        if(solicitud.Validar(filas.Select(x=>x.Rut)) is string error) throw new ArgumentException(error);
        if(personas.Count(p=>p.Calidad=="Principal")!=1 || personas.Any(p=>p.Calidad=="Pendiente" ||
            (p.Calidad!="Otro" && p.Calidad!=ClasificarCarga.AvalVinculado && p.Tipo==null) || p.Tipo=="Juridica" && p.Representante==null && p.Separacion==null))
            throw new ArgumentException("Completa principal, calidades, tipos de persona y representación legal.");
        var causa=new Causa(k.Rit,g.Tribunal,g.Caratula,filas.Min(x=>x.FechaEncargo)!.Value);
        causa.AsignarTipoCausa(g.TipoCausaId.Value,k.Rit[2..],k.Rit[..1]);
        Demandado? principal=null;
        foreach(var p in personas.OrderByDescending(x=>x.Calidad=="Principal"))
        {
            var nombres=filas.Where(x=>x.Rut==p.Rut).Select(x=>x.NombreNotificado).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            if(p.Calidad==ClasificarCarga.AvalVinculado)
            {
                if(!solicitud.VinculoValido(p,nombres) || principal==null ||
                   principal.Avales.Count(a=>a.Rut==CalidadNotificado.Canonico(p.Rut))!=1)
                    throw new ArgumentException("El notificado debe coincidir con un único aval ya registrado.");
                continue;
            }
            if(p.Separacion is {} s)
            {
                if(!s.Cubre(nombres)) throw new ArgumentException("Revisa la asignación de las gestiones de origen.");
                principal=causa.AgregarDemandado(s.Principal.Nombre,
                    p.Tipo=="Natural" ? TipoPersonaDemandada.Natural : TipoPersonaDemandada.Juridica,true,
                    CalidadNotificado.Canonico(s.Principal.Rut),s.Representante?.Nombre.Trim(),
                    CalidadNotificado.Canonico(s.Representante?.Rut));
                foreach(var aval in s.Avales)
                    principal.AgregarAval(aval.Nombre,TipoPersonaDemandada.Natural,CalidadNotificado.Canonico(aval.Rut));
                continue;
            }
            if(nombres.Length!=1 || SeparacionCarga.Requiere(nombres))
                throw new ArgumentException("Revisa y separa los nombres del notificado.");
            var nombre=Nombre(filas.First(x=>x.Rut==p.Rut).NombreNotificado);
            if(nombre.Length is 0 or >200) throw new ArgumentException("Revisa el nombre del notificado.");
            var tipo=p.Tipo=="Juridica"?TipoPersonaDemandada.Juridica:TipoPersonaDemandada.Natural;
            var rut=CalidadNotificado.Canonico(p.Rut);
            var rep=CalidadNotificado.Canonico(p.RutRepresentante);
            if(p.Calidad=="Aval") principal!.AgregarAval(nombre,tipo,rut,p.Representante,rep);
            else if(p.Calidad!="Otro"){
                var parte=causa.AgregarDemandado(nombre,tipo,p.Calidad=="Principal",rut,p.Representante,rep);
                if(parte.EsPrincipal) principal=parte;
            }
        }
        foreach(var x in filas)
        {
            if(!codigos.TryGetValue(Normalizar(x.Diligencia),out var codigo))
                throw new ArgumentException($"Falta vincular el encargo «{x.Diligencia}» al catálogo activo.");
            var d=causa.AgregarDiligencia(x.Diligencia);
            d.ActualizarDatos(x.Diligencia,(TipoDiligencia)codigo,null,receptor,x.Direccion,x.Comuna,
                $"Importación histórica · {x.IdGestion}" + (x.NumeroRecibo==null?"":$" · Recibo de origen {x.NumeroRecibo}"));
            d.CargarHistoria(x.FechaEncargo!.Value,x.FechaEjecucion,x.Resultado);
        }
        if(filas.Max(x=>x.FechaEjecucion) is DateTime ultima) causa.RegistrarGestion(ultima);
        return causa;
    }

    public async Task Guardar(Trabajo[] trabajos,Guid usuario,Guid lote,CancellationToken ct)
    {
        foreach(var t in trabajos)
        {
            var c=t.Causa!;
            db.Causas.Add(c);
            var decisiones=JsonSerializer.Deserialize<CalidadNotificado[]>(t.Datos.First().Decisiones)!.ToDictionary(p=>p.Rut);
            foreach(var (x,d) in t.Datos.Zip(c.Diligencias))
            {
                var destino=decisiones[x.Rut].Separacion?.Destino(x.NombreNotificado);
                var rut=CalidadNotificado.Canonico(destino?.Rut??x.Rut);
                var parte=c.Demandados.SingleOrDefault(p=>p.Rut==rut)?.Id ??
                    c.Demandados.SelectMany(p=>p.Avales).SingleOrDefault(p=>p.Rut==rut)?.Id;
                if(decisiones[x.Rut].Calidad==ClasificarCarga.AvalVinculado &&
                    (parte==null || !c.Demandados.SelectMany(p=>p.Avales).Any(av=>av.Id==parte && av.Rut==rut)))
                    throw new InvalidOperationException("No se encontró el aval vinculado para la gestión.");
                var e=db.Entry(d);
                e.Property("PersonaNotificadaId").CurrentValue=parte;
                e.Property("NombreNotificado").CurrentValue=destino?.Nombre.Trim()??Nombre(x.NombreNotificado);
                e.Property("RutNotificado").CurrentValue=rut;
            }
        }
        await db.SaveChangesAsync(ct);
        foreach(var t in trabajos)
        {
            var c=t.Causa!;
            var k=t.Vista.Clave;
            if(c.Diligencias.Count!=t.Datos.Length || c.Diligencias.Any(d=>d.ReceptorJudicialId!=Receptor))
                throw new InvalidOperationException("No se pudo verificar la asignación de receptor.");
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT dbo.JurigestIncorporaciones(CausaId,Lote,TribunalId,Rit,Revision,UsuarioId,Gestiones,Partes)
                VALUES({c.Id},{lote},{k.TribunalId},{k.Rit},{k.Revision},{usuario},{t.Datos.Length},{t.Vista.Personas})
                """,ct);
            foreach(var (x,d) in t.Datos.Zip(c.Diligencias))
                await db.Database.ExecuteSqlInterpolatedAsync($"""
                    INSERT dbo.JurigestVinculoHistorico(IdGestion,VersionId,TribunalId,Rit,Revision,CausaId,DiligenciaId,NumeroReciboOrigen)
                    VALUES({x.IdGestion},{x.VersionId},{k.TribunalId},{k.Rit},{k.Revision},{c.Id},{d.Id},{x.NumeroRecibo})
                    """,ct);
        }
    }
}
