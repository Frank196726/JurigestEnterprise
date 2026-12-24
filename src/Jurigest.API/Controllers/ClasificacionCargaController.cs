using System.Security.Claims;
using System.Text.Json;
using Jurigest.API.Security;
using Jurigest.Domain.Judicial;
using Jurigest.Persistence.Context;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Jurigest.API.Controllers;

[ApiController, Route("api/carga-patricio"), Authorize(Policy = "CausasEscritura")]
[Authorize(Policy = "CausasLectura")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class ClasificacionCargaController(JurigestDbContext db, AccesoReceptores acceso) : ControllerBase
{
    private sealed record Fila(Guid TribunalId, string Rit, string Tribunal, string Rut, string NombreNotificado,
        string Caratula, long VersionOrigen, int Revision, string? Decisiones, long? VersionGuardada, bool Existente);

    private async Task<bool> Permitido(CancellationToken ct)
    {
        var filtro = await acceso.ObtenerFiltroAsync(ct);
        return filtro is null || filtro.EsPropio(Guid.Parse("F8A1A3F3-40DE-4754-AC57-1DFC11686E8E"), null);
    }

    private IQueryable<Fila> Filas() => db.Database.SqlQueryRaw<Fila>("SELECT * FROM dbo.CargaPatricioPanel");

    [HttpGet]
    public async Task<IActionResult> Listar(CancellationToken ct)
    {
        if (!Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier),out _) || !await Permitido(ct)) return Forbid();
        var filas = await Filas().ToListAsync(ct);
        var enlaces=(await IncorporacionPatricio.Vinculos(db,ct)).ToLookup(x=>(x.TribunalId,x.Rit));
        var alertas=await new IncorporacionPatricio(db).Observaciones(ct);
        return Ok(Agrupar(filas, key => enlaces[key].FirstOrDefault()?.CausaId)
            .Select(c=>c with {AccionRequerida=c.IncorporadaId==null && alertas.Contains((c.TribunalId,c.Rit))}).ToArray());
    }

    private static CasoCarga[] Agrupar(IEnumerable<Fila> filas, Func<(Guid TribunalId, string Rit), Guid?> incorporada) =>
        filas.GroupBy(f => (f.TribunalId, f.Rit)).Select(g =>
        {
            var f = g.First();
            var cambio = f.VersionGuardada.HasValue && f.VersionGuardada != f.VersionOrigen;
            var previas = f.Decisiones is null || cambio ? new Dictionary<string,CalidadNotificado>() :
                JsonSerializer.Deserialize<CalidadNotificado[]>(f.Decisiones)!.ToDictionary(p => p.Rut);
            return new CasoCarga(f.TribunalId,f.Rit,f.Tribunal,g.Select(x => x.Caratula).Distinct(StringComparer.OrdinalIgnoreCase).Order().ToArray(),
                f.VersionOrigen,f.Revision,f.Existente,cambio,
                g.GroupBy(x => x.Rut).Select(p => new PersonaCarga(p.Key,p.Select(x => x.NombreNotificado).Distinct().Order().ToArray(),
                    previas.GetValueOrDefault(p.Key)?.Calidad ?? "Pendiente",
                    previas.GetValueOrDefault(p.Key)?.Tipo,previas.GetValueOrDefault(p.Key)?.Representante,
                    previas.GetValueOrDefault(p.Key)?.RutRepresentante,previas.GetValueOrDefault(p.Key)?.Separacion)).OrderBy(p => p.Rut).ToArray(),incorporada(g.Key));
        }).OrderBy(x => x.Rit).ThenBy(x => x.Tribunal).ToArray();

    private sealed record ResumenRol(string Rit, Guid TribunalId, int Gestiones);

    private sealed record LineaPanel(Guid? TribunalId,string? Rit,string? Tribunal,string IdGestion,
        int Fila,string? Diligencia,DateTime? FechaEncargo,DateTime? FechaEjecucion,string? Resultado,
        int RutValido,Guid? CausaId);

    [HttpGet("panel")]
    public async Task<IActionResult> Panel(CancellationToken ct)
    {
        if (!Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier),out _) || !await Permitido(ct))
            return Forbid();
        var filas = await db.Database.SqlQueryRaw<LineaPanel>("""
            SELECT g.TribunalId,g.Rit,g.Tribunal,g.IdGestion,CAST(g.Fila AS int) Fila,g.Diligencia,
                   v.FechaEncargo,v.FechaEjecucion,v.Resultado,g.RutValido,h.CausaId
            """ + " " + IncorporacionPatricio.Historial + " " + """
            LEFT JOIN dbo.JurigestVinculoHistorico h ON h.IdGestion=g.IdGestion AND h.VersionId=g.VersionId
                AND h.TribunalId=g.TribunalId AND h.Rit=g.Rit
            """).ToListAsync(ct);
        var enlaces=filas.Where(f=>f.CausaId.HasValue && f.TribunalId.HasValue && f.Rit!=null)
            .ToLookup(f=>(f.TribunalId!.Value,f.Rit!));
        var casos=Agrupar(await Filas().ToListAsync(ct), k=>enlaces[k].FirstOrDefault()?.CausaId)
            .ToDictionary(c=>(c.TribunalId,c.Rit));
        // Se usa la misma validación que en la vista previa, sin emitir tickets ni guardar causas.
        var claves=casos.Values.Where(c=>c.PuedePrevisualizar())
            .Select(c=>new ClaveCarga(c.TribunalId,c.Rit,c.Revision,c.VersionOrigen)).ToArray();
        var bloqueos=new Dictionary<(Guid,string),string?>();
        if(claves.Length>0)
            foreach(var t in await new IncorporacionPatricio(db).Preparar(claves,ct))
                bloqueos[(t.Vista.Clave.TribunalId,t.Vista.Clave.Rit)]=t.Vista.Bloqueo;

        var panel=new List<GrupoMigracion>();
        foreach(var grupo in filas.GroupBy(f=>(f.TribunalId,f.Rit,
            SinClave:f.TribunalId==null || string.IsNullOrWhiteSpace(f.Rit) ? f.IdGestion : null)))
        {
            var f=grupo.First();
            var clave=(f.TribunalId.GetValueOrDefault(),f.Rit??"");
            casos.TryGetValue(clave,out var caso);
            var datos=grupo.OrderBy(g=>g.Fila).Select(g=>new DetalleMigracion(g.IdGestion,g.Fila,
                g.Diligencia??"Sin diligencia",g.FechaEncargo,g.FechaEjecucion,g.Resultado,g.CausaId.HasValue)).ToArray();
            var id=grupo.FirstOrDefault(g=>g.CausaId.HasValue)?.CausaId;
            var rut=grupo.Any(g=>g.RutValido!=1) || caso?.Personas.Any(p=>p.Separacion?.RutPendiente==true)==true;
            var revisar=bloqueos.TryGetValue(clave,out var motivo);
            var estado=grupo.Key.SinClave!=null ? "Sin ROL o tribunal" :
                id!=null ? (datos.All(g=>g.Incorporada) ? "Incorporada" : "Revisar vínculos") :
                rut ? "RUT pendiente" :
                caso==null ? "Revisar origen" :
                revisar ? (motivo==null ? "Lista para incorporar" : "Revisar historial") :
                caso.Existente || caso.CambioOrigen || caso.Caratulas.Length!=1 ? "Revisar clasificación" :
                "Pendiente de clasificación";
            panel.Add(new(f.TribunalId,f.Rit,f.Tribunal??"Tribunal pendiente",estado,id,
                caso!=null,revisar,rut,motivo,datos));
        }
        return Ok(panel.ToArray());
    }

    [HttpGet("pendientes")]
    public async Task<IActionResult> Pendientes([FromQuery] string rit, CancellationToken ct)
    {
        if (!Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out _) || !await Permitido(ct))
            return Forbid();

        var rol = IdentificacionCausa.NormalizarRol(rit);
        var numero = IdentificacionCausa.NumeroRol(rol);
        var sufijo = numero is null ? null : "%-" + numero;
        var resumen = await db.Database.SqlQuery<ResumenRol>($"""
            SELECT c.Rit, c.TribunalId, CAST(c.Gestiones AS int) AS Gestiones
            FROM dbo.CargaPatricioCausas c
            WHERE (c.Rit={rol} OR c.Rit LIKE {sufijo})
              AND NOT EXISTS (SELECT 1 FROM dbo.JurigestVinculoHistorico h
                              WHERE h.TribunalId=c.TribunalId AND h.Rit=c.Rit)
            """).ToListAsync(ct);
        var totales = resumen.Where(f => f.Rit == rol || (numero != null && IdentificacionCausa.NumeroRol(f.Rit) == numero))
            .ToDictionary(f => (f.TribunalId, f.Rit), f => f.Gestiones);
        if (totales.Count == 0) return Ok(Array.Empty<PendienteRol>());
        var roles = totales.Keys.Select(k => k.Rit).Distinct().ToArray();
        var filas = await Filas().Where(f => roles.Contains(f.Rit)).ToListAsync(ct);
        var casos = Agrupar(filas.Where(f => totales.ContainsKey((f.TribunalId, f.Rit))), _ => null);
        return Ok(casos.Select(c =>
        {
            var faltan = new HashSet<string>();
            foreach (var persona in c.Personas)
            {
                if (persona.Separacion is not {} s) continue;
                if (string.IsNullOrWhiteSpace(s.Principal.Rut)) faltan.Add("demandado principal");
                if (s.Representante != null && string.IsNullOrWhiteSpace(s.Representante.Rut)) faltan.Add("representante legal");
                if (s.Avales.Any(a => string.IsNullOrWhiteSpace(a.Rut))) faltan.Add("avalista");
            }
            return new PendienteRol(c.Rit, c.TribunalId, c.Tribunal, totales[(c.TribunalId,c.Rit)],
                faltan.ToArray(), c.PuedePrevisualizar());
        }).ToArray());
    }

    [HttpPut]
    public async Task<IActionResult> Guardar(ClasificarCarga solicitud,CancellationToken ct)
    {
        if (!Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier),out var usuario) || !await Permitido(ct)) return Forbid();
        var id = solicitud.TribunalId;
        var rit = solicitud.Rit;
        var filas = await Filas().Where(x => x.TribunalId == id && x.Rit == rit).ToListAsync(ct);
        if (filas.Count == 0) return NotFound();
        if (filas.Select(x => x.Caratula).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=1)
            return Conflict("Revisa la carátula antes de guardar.");
        var error = solicitud.Validar(filas.Select(x => x.Rut), permitirRutPendiente:true);
        if (error != null) return BadRequest(error);
        foreach(var p in solicitud.Personas)
        {
            var nombres=filas.Where(x=>x.Rut==p.Rut).Select(x=>x.NombreNotificado).Distinct().ToArray();
            if(!solicitud.VinculoValido(p,nombres))
                return BadRequest("El nombre o RUT del notificado no coincide con el aval de la separación.");
            if(p.Separacion is {} s && !s.Cubre(nombres) || p.Separacion==null && SeparacionCarga.Requiere(nombres))
                return BadRequest("Confirma la separación de los textos originales.");
        }
        var origen = solicitud.VersionOrigen;
        var rev = solicitud.Revision;
        if (filas[0].VersionOrigen != origen || filas[0].Revision != rev) return Conflict();
        var json = JsonSerializer.Serialize(solicitud.Personas.Select(p => p with {
            Representante = p.Representante?.Trim(),
            RutRepresentante = CalidadNotificado.Canonico(p.RutRepresentante)
        }));
        var n = await db.Database.ExecuteSqlInterpolatedAsync($@"
            INSERT dbo.CargaPatricioClasificacion(TribunalId,Rit,Revision,VersionOrigen,UsuarioId,Decisiones)
            SELECT {id},{rit},{rev}+1,{origen},{usuario},{json}
            WHERE NOT EXISTS (SELECT 1 FROM dbo.JurigestVinculoHistorico WITH (UPDLOCK,HOLDLOCK) WHERE TribunalId={id} AND Rit={rit})
              AND {rev} = (SELECT ISNULL(MAX(Revision),0) FROM dbo.CargaPatricioClasificacion WITH (UPDLOCK,HOLDLOCK)
                            WHERE TribunalId={id} AND Rit={rit})
              AND {origen} = (SELECT MAX(VersionId) FROM dbo.CargaPatricioGestiones
                               WHERE TribunalId={id} AND Rit={rit} AND RutValido=1)",ct);
        return n == 1 ? NoContent() : Conflict();
    }
    private sealed record Pase(Guid Usuario,ClaveCarga[] Claves,string Version);
    private static readonly Microsoft.Extensions.Caching.Memory.MemoryCache Pases =
        new(new Microsoft.Extensions.Caching.Memory.MemoryCacheOptions { SizeLimit=256 });
    private static string Version(IncorporacionPatricio.Trabajo[] items) =>
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(
            items.Select(x=>new {x.Vista,x.Datos,Tipos=x.Causa?.Diligencias.Select(d=>new {d.Tipo,d.ReceptorJudicial})}))));

    [HttpPost("vista-previa"),Authorize(Policy="DiligenciasGestion")]
    public async Task<IActionResult> Previsualizar(ClaveCarga[] claves,CancellationToken ct)
    {
        if(!Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier),out var usuario)||!await Permitido(ct))return Forbid();
        if(claves is not {Length:>0 and <= 100} || claves.Any(x=>x==null||string.IsNullOrWhiteSpace(x.Rit)) ||
           claves.Select(x=>(x.TribunalId,x.Rit)).Distinct().Count()!=claves.Length)return BadRequest();
        var trabajos=await new IncorporacionPatricio(db).Preparar(claves,ct);
        var aptos=trabajos.Where(t=>t.Causa!=null).ToArray();
        var ticket=Guid.Empty;
        if(aptos.Length>0){
            ticket=Guid.NewGuid();
            using var entrada=Pases.CreateEntry(ticket);
            entrada.Size=1;
            entrada.AbsoluteExpirationRelativeToNow=TimeSpan.FromMinutes(10);
            entrada.Value=new Pase(usuario,aptos.Select(t=>t.Vista.Clave).ToArray(),Version(aptos));
        }
        return Ok(new LoteCarga(ticket,trabajos.Select(t=>t.Vista).ToArray()));
    }

    [HttpPost("vincular-encargo"),Authorize(Policy="DiligenciasGestion")]
    public async Task<IActionResult> VincularEncargo(VincularCarga solicitud,CancellationToken ct)
    {
        if(!Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier),out var usuario)||!await Permitido(ct))return Forbid();
        var clave=solicitud.Clave;
        if(clave==null || string.IsNullOrWhiteSpace(clave.Rit) || solicitud.Destino==null || solicitud.Texto==null)
            return BadRequest();
        await using var tx=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable,ct);
        await db.Database.ExecuteSqlRawAsync("""
            DECLARE @r int;
            EXEC @r=sys.sp_getapplock @Resource='JurigestCargaPatricio',@LockMode='Exclusive',@LockOwner='Transaction',@LockTimeout=8000;
            IF @r<0 THROW 51001,'Carga en curso',1;
            """,ct);
        var vista=(await new IncorporacionPatricio(db).Preparar([clave],ct)).Single().Vista;
        var origen=vista.Vinculables?.SingleOrDefault(v=>v.Texto==solicitud.Texto);
        var destino=vista.Opciones?.SingleOrDefault(o=>o==solicitud.Destino);
        if(origen==null || destino==null || origen.UltimoId!=solicitud.UltimoId)return Conflict();
        if(origen.Destino==destino)return NoContent();
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT dbo.JurigestVinculosEncargo(TribunalId,Rit,Revision,VersionOrigen,Texto,EncargoId,Nombre,Codigo,UsuarioId)
            VALUES({clave.TribunalId},{clave.Rit},{clave.Revision},{clave.VersionOrigen},{origen.Texto},
                   {destino.Id},{destino.Nombre},{destino.Codigo},{usuario})
            """,ct);
        await tx.CommitAsync(ct);
        return NoContent();
    }

    [HttpPost("corregir-historial"),Authorize(Policy="DiligenciasGestion")]
    public async Task<IActionResult> Corregir(CorregirHistorial solicitud,CancellationToken ct)
    {
        if(!Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier),out var usuario)||!await Permitido(ct))return Forbid();
        var clave=solicitud.Clave;
        if(clave==null || string.IsNullOrWhiteSpace(clave.Rit) || solicitud.Gestiones is not {Length:>0} ||
            solicitud.Gestiones.Any(x=>x==null) ||
            solicitud.Gestiones.DistinctBy(x=>x.VersionId).Count()!=solicitud.Gestiones.Length) return BadRequest();
        await using var tx=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable,ct);
        await db.Database.ExecuteSqlRawAsync("""
            DECLARE @r int;
            EXEC @r=sys.sp_getapplock @Resource='JurigestCargaPatricio',@LockMode='Exclusive',@LockOwner='Transaction',@LockTimeout=8000;
            IF @r<0 THROW 51001,'Carga en curso',1;
            """,ct);
        var actual=(await new IncorporacionPatricio(db).Preparar([clave],ct)).Single().Vista.Revisar;
        if(actual==null || actual.Length!=solicitud.Gestiones.Length) return Conflict();
        var propuestas=solicitud.Gestiones.ToDictionary(x=>x.VersionId);
        var cambios=0;
        foreach(var origen in actual)
        {
            if(!propuestas.TryGetValue(origen.VersionId,out var fila) || fila.CorreccionId!=origen.CorreccionId ||
                fila.IdGestion!=origen.IdGestion || fila.Diligencia!=origen.Diligencia) return Conflict();
            if(origen.Problema()==null)
            {
                if(fila!=origen) return BadRequest();
                continue;
            }
            if(fila.Problema()!=null) return BadRequest();
            var resultado=string.IsNullOrWhiteSpace(fila.Resultado) ? null : fila.Resultado.Trim();
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT dbo.JurigestCorreccionesCarga
                    (VersionId,TribunalId,Rit,Revision,EncargoAnterior,EjecucionAnterior,ResultadoAnterior,
                     Encargo,Ejecucion,Resultado,UsuarioId)
                VALUES({origen.VersionId},{clave.TribunalId},{clave.Rit},{clave.Revision},
                       {origen.Encargo},{origen.Ejecucion},{origen.Resultado},
                       {fila.Encargo!.Value.Date},{fila.Ejecucion?.Date},{resultado},{usuario})
                """,ct);
            cambios++;
        }
        if(cambios==0) return BadRequest();
        await tx.CommitAsync(ct);
        return NoContent();
    }

    [HttpPost("confirmar"),Authorize(Policy="DiligenciasGestion")]
    public async Task<IActionResult> Confirmar(ConfirmarCarga solicitud,CancellationToken ct)
    {
        if(!Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier),out var usuario)||!await Permitido(ct))return Forbid();
        if(!Pases.TryGetValue(solicitud.Ticket,out var valor)||valor is not Pase pase||pase.Usuario!=usuario)return Conflict();
        Pases.Remove(solicitud.Ticket);
        try
        {
            await using var tx=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable,ct);
            await db.Database.ExecuteSqlRawAsync("""
                DECLARE @r int;
                EXEC @r=sys.sp_getapplock @Resource='JurigestCargaPatricio',@LockMode='Exclusive',@LockOwner='Transaction',@LockTimeout=8000;
                IF @r<0 THROW 51001,'Carga en curso',1;
                """,ct);
            var servicio=new IncorporacionPatricio(db);
            var trabajos=await servicio.Preparar(pase.Claves,ct);
            if(trabajos.Any(t=>t.Causa==null)||Version(trabajos)!=pase.Version)return Conflict();
            await servicio.Guardar(trabajos,usuario,solicitud.Ticket,ct);
            await tx.CommitAsync(ct);
            return Ok(new LoteCarga(solicitud.Ticket,trabajos.Select(t=>t.Vista with{CausaId=t.Causa!.Id}).ToArray()));
        }
        catch(Exception ex) when(ex is DbUpdateException or System.Data.Common.DbException or InvalidOperationException)
        {
            HttpContext.RequestServices.GetRequiredService<ILogger<ClasificacionCargaController>>()
                .LogError(ex,"Error en la incorporación de {Lote}",solicitud.Ticket);
            return Conflict();
        }
    }
}
