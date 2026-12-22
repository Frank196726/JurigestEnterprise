using System.Data;
using Jurigest.Domain.Judicial;
using Jurigest.Domain.Judicial.Catalogos;
using Jurigest.Persistence.Context;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Jurigest.API.Controllers;

[ApiController, Route("api/administracion/catalogos/{grupo}")]
[Authorize(Policy="Administracion")]
[ResponseCache(NoStore=true, Location=ResponseCacheLocation.None)]
public sealed class AdministracionCatalogosController(JurigestDbContext db) : ControllerBase
{
    public record Fila(Guid Id,string Nombre,bool Activo,int? Codigo,decimal? Arancel);
    public record Cambio(string Nombre,bool Activo,int? Codigo,decimal? Arancel,Fila? Original);

    private IQueryable<Fila>? Consulta(string grupo) => grupo switch
    {
        "tipos" => db.TiposDiligencia.Select(x=>new Fila(x.Id,x.Nombre,x.Activo,x.CodigoSistema,null)),
        "encargadas" => db.DiligenciasEncargadas.Select(x=>new Fila(x.Id,x.Nombre,x.Activo,x.CodigoTipoDiligencia,null)),
        "realizadas" => db.DiligenciasRealizadas.Select(x=>new Fila(x.Id,x.Nombre,x.Activo,x.CodigoTipoDiligencia,x.Arancel)),
        "tribunales" => db.Tribunales.Select(x=>new Fila(x.Id,x.Nombre,x.Activo,null,null)),
        "abogados" => db.Abogados.Select(x=>new Fila(x.Id,x.Nombre,x.Activo,null,null)),
        "comunas" => db.Comunas.Select(x=>new Fila(x.Id,x.Nombre,x.Activo,null,null)),
        "receptores" => db.ReceptoresJudiciales.Select(x=>new Fila(x.Id,x.Nombre,x.Activo,null,null)),
        _ => null
    };

    [HttpGet]
    public async Task<IActionResult> Listar(string grupo,CancellationToken ct)
    {
        var q=Consulta(grupo);
        if(q is null) return NotFound();
        return Ok((await q.ToListAsync(ct)).OrderBy(x=>x.Nombre).ThenBy(x=>x.Codigo));
    }

    [HttpPost]
    public Task<IActionResult> Crear(string grupo,Cambio cambio,CancellationToken ct)
        => Guardar(grupo,null,cambio,ct);

    [HttpPut("{id:guid}")]
    public Task<IActionResult> Editar(string grupo,Guid id,Cambio cambio,CancellationToken ct)
        => Guardar(grupo,id,cambio,ct);

    private async Task<IActionResult> Guardar(string grupo,Guid? id,Cambio cambio,CancellationToken ct)
    {
        var consulta=Consulta(grupo);
        if(consulta is null) return NotFound();
        var nombre=cambio.Nombre?.Trim()??"";
        var max=grupo is "comunas" or "tipos" ? 150 : 200;
        if(nombre.Length==0 || nombre.Length>max)
            return BadRequest(new {mensaje=$"Ingresa un nombre de hasta {max} caracteres."});
        if(cambio.Arancel.HasValue && grupo!="realizadas")
            return BadRequest(new {mensaje="El arancel corresponde a una diligencia realizada."});
        if(id is null && (!cambio.Activo || cambio.Original!=null)) return BadRequest();
        await using var tx=db.Database.IsRelational()
            ? await db.Database.BeginTransactionAsync(IsolationLevel.Serializable,ct) : null;
        try
        {
            var filas=await consulta.ToListAsync(ct);
            var anterior=filas.SingleOrDefault(x=>x.Id==id);
            if(id.HasValue && anterior==null) return NotFound();
            if(anterior!=cambio.Original)
                return Conflict(new {mensaje="Otro usuario modificó el registro. Actualiza el listado."});
            var codigo=cambio.Codigo;
            if(id.HasValue && codigo!=anterior!.Codigo)
                return BadRequest(new {mensaje="El código vinculado se conserva. Crea otro registro si necesitas cambiar de tipo."});
            if(grupo=="tipos" && !id.HasValue)
                codigo=checked(Math.Max(99,filas.Max(x=>x.Codigo)??99)+1);
            if(grupo is not ("tipos" or "encargadas" or "realizadas") && codigo!=null) return BadRequest();
            if(grupo is "encargadas" or "realizadas" && cambio.Activo &&
                (codigo is null or <=0 || !await db.TiposDiligencia.AnyAsync(t=>t.CodigoSistema==codigo && t.Activo,ct)))
                return BadRequest(new {mensaje="Selecciona un tipo de diligencia activo."});
            if(filas.Any(x=>x.Id!=id && string.Equals(x.Nombre.Trim(),nombre,StringComparison.OrdinalIgnoreCase)
                && (grupo!="realizadas" || x.Codigo==codigo)))
                return Conflict(new {mensaje="El nombre ya existe. Revisa también los registros inactivos."});
            if(grupo=="tipos" && !cambio.Activo && codigo!=null &&
                (await db.DiligenciasEncargadas.AnyAsync(x=>x.Activo && x.CodigoTipoDiligencia==codigo,ct) ||
                 await db.DiligenciasRealizadas.AnyAsync(x=>x.Activo && x.CodigoTipoDiligencia==codigo,ct)))
                return Conflict(new {mensaje="El tipo tiene diligencias activas. Revisa sus vínculos antes de desactivarlo."});
            if(grupo=="realizadas" && codigo==112 && anterior?.Nombre=="Búsqueda" && (nombre!=anterior.Nombre || !cambio.Activo))
                return Conflict(new {mensaje="Búsqueda se utiliza en la selección de resultados. Solo se puede modificar su arancel."});
            if(grupo=="tribunales" && anterior!=null && nombre!=anterior.Nombre &&
                await db.Causas.AnyAsync(x=>x.Tribunal==anterior.Nombre,ct))
                return Conflict(new {mensaje="El tribunal identifica causas existentes. Conserva su nombre para evitar duplicados."});
            if(grupo=="receptores" && anterior!=null && !cambio.Activo &&
                await db.UsuariosReceptores.AnyAsync(x=>x.ReceptorJudicialId==id,ct))
                return Conflict(new {mensaje="Hay usuarios vinculados al receptor. Revisa primero esas asignaciones."});
            if(cambio.Arancel is decimal monto) MontoEstampe.Validar(monto);
            var clave=id??Guid.NewGuid();
            switch(grupo)
            {
                case "tipos":
                {
                    var x=id.HasValue ? await db.TiposDiligencia.SingleAsync(e=>e.Id==clave,ct)
                        : new TipoDiligenciaCatalogo(clave,nombre,codigo);
                    if(!id.HasValue) db.TiposDiligencia.Add(x);
                    else x.CambiarNombre(nombre);
                    if(cambio.Activo) x.Activar(); else x.Desactivar();
                    break;
                }
                case "encargadas":
                {
                    var x=id.HasValue ? await db.DiligenciasEncargadas.SingleAsync(e=>e.Id==clave,ct)
                        : new DiligenciaEncargadaCatalogo(clave,nombre,codigo);
                    if(!id.HasValue) db.DiligenciasEncargadas.Add(x);
                    else x.CambiarNombre(nombre);
                    if(cambio.Activo) x.Activar(); else x.Desactivar();
                    break;
                }
                case "realizadas":
                {
                    var x=id.HasValue ? await db.DiligenciasRealizadas.SingleAsync(e=>e.Id==clave,ct)
                        : new DiligenciaRealizadaCatalogo(clave,nombre,codigo!.Value);
                    if(!id.HasValue) db.DiligenciasRealizadas.Add(x);
                    else x.CambiarNombre(nombre);
                    if(cambio.Activo) x.Activar(); else x.Desactivar();
                    x.CambiarArancel(cambio.Arancel);
                    break;
                }
                case "tribunales":
                {
                    var x=id.HasValue ? await db.Tribunales.SingleAsync(e=>e.Id==clave,ct)
                        : new TribunalCatalogo(clave,nombre);
                    if(!id.HasValue) db.Tribunales.Add(x);
                    else x.CambiarNombre(nombre);
                    if(cambio.Activo) x.Activar(); else x.Desactivar();
                    break;
                }
                case "abogados":
                {
                    var x=id.HasValue ? await db.Abogados.SingleAsync(e=>e.Id==clave,ct)
                        : new AbogadoCatalogo(clave,nombre);
                    if(!id.HasValue) db.Abogados.Add(x);
                    else x.CambiarNombre(nombre);
                    if(cambio.Activo) x.Activar(); else x.Desactivar();
                    break;
                }
                case "comunas":
                {
                    var x=id.HasValue ? await db.Comunas.SingleAsync(e=>e.Id==clave,ct)
                        : new ComunaCatalogo(clave,nombre);
                    if(!id.HasValue) db.Comunas.Add(x);
                    else x.CambiarNombre(nombre);
                    if(cambio.Activo) x.Activar(); else x.Desactivar();
                    break;
                }
                case "receptores":
                {
                    var x=id.HasValue ? await db.ReceptoresJudiciales.SingleAsync(e=>e.Id==clave,ct)
                        : new ReceptorJudicialCatalogo(clave,nombre);
                    if(!id.HasValue) db.ReceptoresJudiciales.Add(x);
                    else x.CambiarNombre(nombre);
                    if(cambio.Activo) x.Activar(); else x.Desactivar();
                    break;
                }
            }
            await db.SaveChangesAsync(ct);
            if(tx!=null) await tx.CommitAsync(ct);
            return Ok(new Fila(clave,nombre,cambio.Activo,codigo,cambio.Arancel));
        }
        catch(ArgumentException e){return BadRequest(new {mensaje=e.Message});}
        catch(DbUpdateException){return Conflict(new {mensaje="No se guardó. Revisa duplicados y actualiza el listado."});}
    }
}
