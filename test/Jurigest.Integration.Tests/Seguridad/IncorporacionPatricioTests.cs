using Jurigest.API.Controllers;
using Jurigest.API.Security;
using Jurigest.Domain.Judicial;
using Jurigest.Persistence.Context;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using System.Security.Claims;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Jurigest.Integration.Tests.Seguridad;

public sealed class IncorporacionPatricioTests
{
    [Fact]
    public void SugiereSinInventarRutYPermiteOtroRepresentante()
    {
        string[] textos=["Ana Pérez, en su calidad de avalista y codeudora solidaria",
            "Beatriz Díaz, representante legal de Empresa Ejemplo EIRL"];
        Assert.True(SeparacionCarga.Requiere(textos));
        Assert.False(SeparacionCarga.Requiere(["Ana Pérez En Calidad De Avalista Y Codeudor Solidario"]));
        var s=SeparacionCarga.Sugerir(textos,"");
        Assert.Equal("Beatriz Díaz",s.Representante!.Nombre);
        Assert.Equal("Empresa Ejemplo EIRL",s.Principal.Nombre);
        Assert.Equal("Ana Pérez",Assert.Single(s.Avales).Nombre);
        Assert.Empty(s.Principal.Rut);
        string? Validar(SeparacionCarga propuesta)=>new ClasificarCarga(Guid.NewGuid(),"C-1-26",1,0,
            [new("333333333","Principal","Juridica",Separacion:propuesta)]).Validar(["333333333"]);
        Assert.NotNull(Validar(s));
        s=s with {Principal=new(s.Principal.Nombre,"333333333"),Representante=new("Beatriz Díaz","111111111"),
            Avales=[new("Ana Pérez","123456785"),new("Otra Persona","222222222")]};
        Assert.Null(Validar(s));
        Assert.NotNull(Validar(s with {Avales=[s.Avales[0],s.Avales[0]]}));
        Assert.NotNull(Validar(s with {Destinos=new(){["x"]=3}}));
        Assert.False(s.Cubre(["otro"]));
    }

    [Theory]
    [InlineData("representada legalmente por don")]
    [InlineData("representada por")]
    [InlineData("representado legalmente por doña")]
    public void DiferenciaEmpresaRepresentanteYAval(string expresion)
    {
        string[] textos=["Ana Pérez, en su calidad de avalista de Comercial Prueba SPA",
            "Comercial Prueba SPA",$"Comercial Prueba SPA, {expresion} Ana Pérez"];
        var s=SeparacionCarga.Sugerir(textos,"");
        Assert.Equal("Comercial Prueba SPA",s.Principal.Nombre);
        Assert.Equal("Ana Pérez",s.Representante!.Nombre);
        Assert.Equal(s.Representante,Assert.Single(s.Avales));
        Assert.Equal(1,s.Destinos[textos[0]]);
        Assert.Equal(0,s.Destinos[textos[1]]);
        Assert.Equal(SeparacionCarga.PorRepresentante,s.Destinos[textos[2]]);
        Assert.Equal(s.Principal,s.Destino(textos[2]));
        Assert.Equal(s.Avales[0],s.Destino(textos[0]));
        Assert.False(SeparacionCarga.DestinoValido(SeparacionCarga.PorRepresentante,false,1));
        Assert.False(SeparacionCarga.DestinoValido(-1,true,1));
        Assert.False(SeparacionCarga.DestinoValido(2,true,1));
    }

    [Fact]
    public void PrincipalNaturalSinRepresentanteConAvalOpcional()
    {
        var s=SeparacionCarga.Sugerir(["Ana Pérez"],"Banco / Pérez");
        Assert.Null(s.Representante);
        Assert.Empty(s.Avales);
        Assert.Equal(0,s.Destinos["Ana Pérez"]);
        s=s with { Principal=new("Ana Pérez","333333333") };
        string? Validar(SeparacionCarga valor,string tipo="Natural") =>
            new ClasificarCarga(Guid.NewGuid(),"C-6-26",1,0,
                [new("333333333","Principal",tipo,Separacion:valor)]).Validar(["333333333"]);
        Assert.Null(Validar(s));
        Assert.False(s.RutPendiente);
        Assert.NotNull(Validar(s,"Juridica"));
        Assert.NotNull(Validar(s with { Principal=new("","333333333") }));
        Assert.NotNull(Validar(s with { Avales=[new("Otro","333333333")] }));
        Assert.Null(Validar(s with { Avales=[new("Aval A","111111111"),new("Aval B","222222222")] }));
    }

    [Fact]
    public void RequierePermisoDeGestion()
    {
        foreach(var nombre in new[]{"Previsualizar","Confirmar","Corregir","VincularEncargo"})
            Assert.Contains(typeof(ClasificacionCargaController).GetMethod(nombre)!.GetCustomAttributes(false),
                a=>a is Microsoft.AspNetCore.Authorization.AuthorizeAttribute {Policy:"DiligenciasGestion"});
    }

    // Prueba explícita sobre SQL Express local y base temporal de nombre aleatorio.
    [Fact]
    public async Task EnsayoSqlLocal()
    {
        if(Environment.GetEnvironmentVariable("JURIGEST_ENSAYO_SQL")!="1") return;
        var nombre="JurigestPrueba_"+Guid.NewGuid().ToString("N");
        var cs=@"Server=lpc:.\SQLEXPRESS;Database="+nombre+";Integrated Security=true;TrustServerCertificate=true;Pooling=false";
        var opciones=new DbContextOptionsBuilder<JurigestDbContext>().UseSqlServer(cs).Options;
        await using var db=new JurigestDbContext(opciones);
        Assert.True(await db.Database.EnsureCreatedAsync());
        try
        {
            var tribunal=Guid.NewGuid();
            var usuario=Guid.NewGuid();
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                CREATE TABLE dbo.JurigestCargaHistorial(VersionId bigint IDENTITY PRIMARY KEY, IdGestion varchar(80), Receptor nvarchar(300),Lote uniqueidentifier,Fila int,Datos nvarchar(max),RolNormalizado nvarchar(60));
                INSERT dbo.Tribunales(Id,Nombre,FechaCreacion,Activo) VALUES({tribunal},N'28° Juzgado Civil de Santiago',GETUTCDATE(),1);
                INSERT dbo.ReceptoresJudiciales(Id,Nombre,FechaCreacion,Activo) VALUES('F8A1A3F3-40DE-4754-AC57-1DFC11686E8E','Receptor de prueba',GETUTCDATE(),1);
                INSERT dbo.DiligenciasEncargadas(Id,Nombre,FechaCreacion,Activo,CodigoTipoDiligencia) VALUES(NEWID(),'Encargo de prueba',GETUTCDATE(),1,1);
                """);
            var root=new DirectoryInfo(AppContext.BaseDirectory);
            while(root!=null && !File.Exists(Path.Combine(root.FullName,"JurigestEnterprise.slnx"))) root=root.Parent;
            foreach(var archivo in new[]{"consolidar_carga_patricio","clasificar_notificados","incorporacion_patricio"}){
                var sql=File.ReadAllText(Path.Combine(root!.FullName,"database",archivo+".sql"));
                sql=sql.Replace("IF DB_NAME() <> 'JurigestEnterprise'","IF DB_NAME() <> '"+nombre+"'");
                await db.Database.OpenConnectionAsync();
                foreach(var batch in Regex.Split(sql,@"(?im)^GO\s*$"))
                    if(!string.IsNullOrWhiteSpace(batch)) await db.Database.ExecuteSqlRawAsync(batch);
                await db.Database.CloseConnectionAsync();
            }
            using var servicios=new ServiceCollection().AddLogging().BuildServiceProvider();
            var contexto=new DefaultHttpContext {RequestServices=servicios,User=new ClaimsPrincipal(new ClaimsIdentity(
                new[]{new Claim(ClaimTypes.NameIdentifier,usuario.ToString())},"Prueba"))};
            var api=new ClasificacionCargaController(db,new AccesoReceptores(db,new HttpContextAccessor{HttpContext=contexto}))
                {ControllerContext=new ControllerContext{HttpContext=contexto}};
            var claves=new List<ClaveCarga>();
            for(int i=1;i<=4;i++){
                var rit=$"C-{i}-26";
                for(int j=0;j<2;j++){
                    var id=$"SIM-{i}-{j}";
                    var datos=JsonSerializer.Serialize(new[]{"Patricio E Bobadilla Cornejo",j==0?"Empresa simulada Deudor Principal":"Aval de prueba",
                        j==0?"33.333.333-3":"12.345.678-5","Calle 1","Comuna",rit,"28° Juzgado Civil de Santiago","Prueba / Empresa","Prueba",
                        "01-10-2026",j==0?"02-10-2026":"Sin fecha ejecución","Encargo de prueba",j==0?"Búsqueda Positiva":"",""});
                    await db.Database.ExecuteSqlInterpolatedAsync($"""
                        INSERT dbo.JurigestCargaHistorial(IdGestion,Receptor,Lote,Fila,Datos,RolNormalizado)
                        VALUES({id},'Patricio E Bobadilla Cornejo',NEWID(),1,{datos},{rit})
                        """);
                }
                var clasif=new ClasificarCarga(tribunal,rit,2*i,0,[
                    new("333333333","Principal","Juridica","Otra persona","11111111-1"),
                    new("123456785",i==4?"Pendiente":"Aval",i==4?null:"Natural")]);
                Assert.IsType<NoContentResult>(await api.Guardar(clasif,default));
                claves.Add(new(tribunal,rit,1,i*2));
            }
            async Task<LoteCarga> Pre(params ClaveCarga[] keys) =>
                Assert.IsType<LoteCarga>(Assert.IsType<OkObjectResult>(await api.Previsualizar(keys,default)).Value);
            // Forzar un fallo en el segundo expediente de la base temporal.
            await db.Database.ExecuteSqlRawAsync("ALTER TABLE dbo.JurigestIncorporaciones ADD CONSTRAINT FalloPrueba CHECK (Rit <> 'C-2-26')");
            var fallido=await Pre(claves[0],claves[1]);
            Assert.IsType<ConflictResult>(await api.Confirmar(new(fallido.Ticket),default));
            db.ChangeTracker.Clear();
            Assert.Empty(await db.Causas.ToListAsync());
            Assert.Empty(await db.Diligencias.ToListAsync());
            Assert.Equal(0,await db.Database.SqlQueryRaw<int>("SELECT COUNT(*) AS [Value] FROM dbo.JurigestVinculoHistorico").SingleAsync());
            await db.Database.ExecuteSqlRawAsync("ALTER TABLE dbo.JurigestIncorporaciones DROP CONSTRAINT FalloPrueba");
            var anterior=await Pre(claves[0]);
            Assert.Empty(await db.Causas.ToListAsync());
            var lote=await Pre(claves[0],claves[1],claves[3]);
            Assert.Single(lote.Casos,x=>x.Bloqueo!=null);
            Assert.IsType<OkObjectResult>(await api.Confirmar(new(lote.Ticket),default));
            Assert.IsType<ConflictResult>(await api.Confirmar(new(lote.Ticket),default));
            Assert.IsType<ConflictResult>(await api.Confirmar(new(anterior.Ticket),default));
            Assert.Equal(2,await db.Causas.CountAsync());
            Assert.Equal(Guid.Empty,(await Pre(claves[0])).Ticket);
            var individual=await Pre(claves[2]);
            Assert.IsType<OkObjectResult>(await api.Confirmar(new(individual.Ticket),default));
            db.ChangeTracker.Clear();
            Assert.Equal(3,await db.Causas.CountAsync());
            Assert.Equal(3,await db.Demandados.CountAsync());
            Assert.Equal(3,await db.AvalesSolidarios.CountAsync());
            Assert.Equal(6,await db.Diligencias.CountAsync());
            Assert.Equal(3,await db.Diligencias.CountAsync(d=>d.FechaGestion!=null));
            Assert.Empty(await db.Recibos.ToListAsync());
            Assert.Equal(3,await db.Database.SqlQueryRaw<int>("SELECT COUNT(*) AS [Value] FROM dbo.JurigestIncorporaciones").SingleAsync());
            Assert.Equal(6,await db.Database.SqlQueryRaw<int>("SELECT COUNT(*) AS [Value] FROM dbo.JurigestVinculoHistorico").SingleAsync());
            var panel=Assert.IsType<CasoCarga[]>(Assert.IsType<OkObjectResult>(await api.Listar(default)).Value);
            Assert.Equal(3,panel.Count(c=>c.IncorporadaId!=null));

            string[] textos=["Ana Pérez, en su calidad de avalista y codeudora solidaria",
                "Ana Pérez, representante legal de Empresa Ejemplo EIRL"];
            for(int j=0;j<4;j++)
            {
                var datos=JsonSerializer.Serialize(new[]{"Patricio E Bobadilla Cornejo",textos[j%2],
                    "33.333.333-3","Calle 1","Comuna","C-5-26","28° Juzgado Civil de Santiago","Prueba / Empresa","Prueba",
                    "01-10-2026","Sin fecha ejecución","Encargo de prueba","",""});
                var id=$"SEP-{j}";
                await db.Database.ExecuteSqlInterpolatedAsync($"""
                    INSERT dbo.JurigestCargaHistorial(IdGestion,Receptor,Lote,Fila,Datos,RolNormalizado)
                    VALUES({id},'Patricio E Bobadilla Cornejo',NEWID(),1,{datos},'C-5-26')
                    """);
            }
            var sugerida=SeparacionCarga.Sugerir(textos,"");
            var ana=new IdentidadCarga("Ana Pérez","123456785");
            var separacion=sugerida with {Principal=new(sugerida.Principal.Nombre,"333333333"),Representante=ana,Avales=[ana]};
            ClasificarCarga Solicitud(SeparacionCarga? sep)=>new(tribunal,"C-5-26",12,0,
                [new("333333333","Principal","Juridica",Separacion:sep)]);
            Assert.IsType<BadRequestObjectResult>(await api.Guardar(Solicitud(null),default));
            var invalida=sugerida with { Principal=new(sugerida.Principal.Nombre,"333333334") };
            Assert.IsType<BadRequestObjectResult>(await api.Guardar(Solicitud(invalida),default));
            Assert.IsType<NoContentResult>(await api.Guardar(Solicitud(sugerida),default));
            var borrador=Assert.IsType<CasoCarga[]>(Assert.IsType<OkObjectResult>(await api.Listar(default)).Value)
                .Single(x=>x.Rit=="C-5-26");
            Assert.True(borrador.Personas.Single().Separacion!.RutPendiente);
            async Task<PendienteRol[]> Buscar(string rol) =>
                Assert.IsType<PendienteRol[]>(
                    Assert.IsType<OkObjectResult>(await api.Pendientes(rol, default)).Value);
            var pendiente = Assert.Single(await Buscar("5-26"));
            Assert.Equal(tribunal, pendiente.TribunalId);
            Assert.Equal("C-5-26", pendiente.Rit);
            Assert.True(pendiente.Gestiones > 0);
            Assert.False(pendiente.Clasificada);
            Assert.Contains("avalista", pendiente.Faltantes);
            Assert.Contains("representante legal", pendiente.Faltantes);
            Assert.Empty(await Buscar("C-1-26"));
            Assert.Empty(await Buscar("C-99999-26"));
            var bloqueada=await Pre(new ClaveCarga(tribunal,"C-5-26",1,12));
            Assert.Equal(Guid.Empty,bloqueada.Ticket);
            Assert.Contains("RUT",bloqueada.Casos.Single().Bloqueo);
            Assert.IsType<NoContentResult>(await api.Guardar(Solicitud(separacion) with {Revision=1},default));
            var releido=Assert.IsType<CasoCarga[]>(Assert.IsType<OkObjectResult>(await api.Listar(default)).Value)
                .Single(x=>x.Rit=="C-5-26").Personas.Single();
            Assert.Equal(2,releido.Nombres.Length);
            Assert.Equal(ana,releido.Separacion!.Destino(textos[0]));
            var completa = Assert.Single(await Buscar("C-5-26"));
            Assert.True(completa.Clasificada);
            Assert.Empty(completa.Faltantes);
            var vista=await Pre(new ClaveCarga(tribunal,"C-5-26",2,12));
            Assert.Null(vista.Casos.Single().Bloqueo);
            Assert.IsType<OkObjectResult>(await api.Confirmar(new(vista.Ticket),default));
            Assert.Empty(await Buscar("C-5-26"));
            db.ChangeTracker.Clear();
            var principal=await db.Demandados.Include(x=>x.Avales).SingleAsync(x=>x.Nombre=="Empresa Ejemplo EIRL");
            Assert.Equal("12345678-5",principal.RutRepresentanteLegal);
            var aval=Assert.Single(principal.Avales);
            Assert.Equal(principal.RutRepresentanteLegal,aval.Rut);
            Assert.Equal(10,await db.Diligencias.CountAsync());
            foreach(var id in new[]{principal.Id,aval.Id})
                Assert.Equal(2,await db.Diligencias.CountAsync(x=>EF.Property<Guid?>(x,"PersonaNotificadaId")==id));
            Assert.Empty(await db.Recibos.ToListAsync());

            for (int i=0; i<=1; i++)
            {
                var rolNatural=$"C-{6+i}-26";
                var nombreNatural=$"Persona de prueba {i}";
                var idNatural=$"SIM-NAT-{i}";
                var filaNatural=JsonSerializer.Serialize(new[]{"Patricio E Bobadilla Cornejo",nombreNatural,
                    "33.333.333-3","Calle 1","Comuna",rolNatural,"28° Juzgado Civil de Santiago","Prueba / Persona","Prueba",
                    "01-10-2026",i==0?"21-09-2026":"02-10-2026",i==1?"Encargo sin vínculo":"Encargo de prueba","Búsqueda Positiva","",""});
                await db.Database.ExecuteSqlInterpolatedAsync($"""
                    INSERT dbo.JurigestCargaHistorial(IdGestion,Receptor,Lote,Fila,Datos,RolNormalizado)
                    VALUES({idNatural},'Patricio E Bobadilla Cornejo',NEWID(),1,{filaNatural},{rolNatural})
                    """);
                var origen=Assert.IsType<CasoCarga[]>(Assert.IsType<OkObjectResult>(await api.Listar(default)).Value)
                    .Single(c=>c.Rit==rolNatural);
                var natural=SeparacionCarga.Sugerir(origen.Personas.Single().Nombres,"") with {
                    Principal=new(nombreNatural,"333333333"), Avales=i==0 ? [] : [new("Aval opcional","222222222")] };
                Assert.IsType<NoContentResult>(await api.Guardar(new(tribunal,rolNatural,origen.VersionOrigen,0,
                    [new("333333333","Principal","Natural",Separacion:natural)]),default));
                async Task<GrupoMigracion> ConsultarPanel() =>
                    Assert.IsType<GrupoMigracion[]>(Assert.IsType<OkObjectResult>(await api.Panel(default)).Value)
                        .Single(x=>x.Rit==rolNatural && x.TribunalId==tribunal);
                if(i==1)
                {
                    var key=new ClaveCarga(tribunal,rolNatural,1,origen.VersionOrigen);
                    var sinDestino=await Pre(key);
                    Assert.Equal(Guid.Empty,sinDestino.Ticket);
                    var item=sinDestino.Casos.Single();
                    var falta=Assert.Single(item.Vinculables!);
                    Assert.Null(falta.Destino);
                    var destino=item.Opciones!.Single(o=>o.Nombre=="Encargo de prueba");
                    var asignar=new VincularCarga(key,falta.Texto,0,destino);
                    Assert.IsType<ConflictResult>(await api.VincularEncargo(asignar with {Destino=destino with {Id=Guid.NewGuid()}},default));
                    Assert.IsType<NoContentResult>(await api.VincularEncargo(asignar,default));
                    Assert.IsType<ConflictResult>(await api.VincularEncargo(asignar,default));
                    Assert.Equal(destino,(await Pre(key)).Casos.Single().Vinculables!.Single().Destino);
                }
                var grupo=await ConsultarPanel();
                Assert.Equal(i==0,Assert.Single(grupo.Gestiones).FechaInvalida());
                Assert.Equal(i!=0,grupo.Lista());
                Assert.False(grupo.Completa());
                var buscada=Assert.Single(await Buscar(rolNatural));
                Assert.True(buscada.Clasificada);
                Assert.Empty(buscada.Faltantes);
                var previaNatural=await Pre(new ClaveCarga(tribunal,rolNatural,1,origen.VersionOrigen));
                if(i==0)
                {
                    var observada=Assert.Single(previaNatural.Casos);
                    Assert.Equal(Guid.Empty,previaNatural.Ticket);
                    var original=Assert.Single(observada.Revisar!);
                    Assert.Contains("10 día",original.Problema());
                    Assert.IsType<BadRequestResult>(await api.Corregir(new(observada.Clave,[original]),default));
                    var nueva=original with {Ejecucion=new DateTime(2026,10,2),Resultado="Resultado corregido"};
                    var cambio=new CorregirHistorial(observada.Clave,[nueva]);
                    Assert.IsType<NoContentResult>(await api.Corregir(cambio,default));
                    Assert.IsType<ConflictResult>(await api.Corregir(cambio,default));
                    Assert.Equal(1,await db.Database.SqlQueryRaw<int>("SELECT COUNT(*) AS [Value] FROM dbo.JurigestCorreccionesCarga WHERE EjecucionAnterior='20260921' AND Ejecucion='20261002' AND Resultado=N'Resultado corregido'").SingleAsync());
                    Assert.Equal(1,await db.Database.SqlQueryRaw<int>("SELECT COUNT(*) AS [Value] FROM dbo.CargaPatricioGestiones WHERE Rit='C-6-26' AND FechaEjecucion='20260921'").SingleAsync());
                    Assert.False(await db.Causas.AnyAsync(c=>c.Rit==rolNatural));
                    previaNatural=await Pre(observada.Clave);
                }
                Assert.Null(previaNatural.Casos.Single().Bloqueo);
                Assert.True((await ConsultarPanel()).Lista());
                Assert.IsType<OkObjectResult>(await api.Confirmar(new(previaNatural.Ticket),default));
                Assert.True((await ConsultarPanel()).Completa());
                db.ChangeTracker.Clear();
                var guardada=await db.Demandados.Include(x=>x.Avales).SingleAsync(x=>x.Nombre==nombreNatural);
                Assert.Equal("Natural",guardada.TipoPersona.ToString());
                Assert.Null(guardada.RepresentanteLegal);
                Assert.Null(guardada.RutRepresentanteLegal);
                Assert.Equal(i,guardada.Avales.Count);
            }
            for(int j=0;j<13;j++)
            {
                var datos=JsonSerializer.Serialize(new[]{"Patricio E Bobadilla Cornejo",j==0?ana.Nombre:textos[j%2],
                    j==0?"12.345.678-5":"33.333.333-3","Calle 1","Comuna","C-8-26","28° Juzgado Civil de Santiago","Prueba / Empresa","Prueba",
                    "01-10-2026","Sin fecha ejecución","Encargo de prueba","",""});
                var id=$"VINC-{j}";
                await db.Database.ExecuteSqlInterpolatedAsync($"""
                    INSERT dbo.JurigestCargaHistorial(IdGestion,Receptor,Lote,Fila,Datos,RolNormalizado)
                    VALUES({id},'Patricio E Bobadilla Cornejo',NEWID(),1,{datos},'C-8-26')
                    """);
            }
            var casoV=Assert.Single(Assert.IsType<CasoCarga[]>(Assert.IsType<OkObjectResult>(await api.Listar(default)).Value),x=>x.Rit=="C-8-26");
            var solicitudV=new ClasificarCarga(tribunal,"C-8-26",casoV.VersionOrigen,0,
                [new("123456785",ClasificarCarga.AvalVinculado),new("333333333","Principal","Juridica",Separacion:separacion)]);
            var sinVinculo=solicitudV with {Personas=[new("123456785","Aval","Natural"),solicitudV.Personas[1]]};
            Assert.IsType<BadRequestObjectResult>(await api.Guardar(sinVinculo,default));
            var distinto=separacion with {Avales=[ana with {Nombre="Otra persona"}],Representante=ana with {Nombre="Otra persona"}};
            Assert.IsType<BadRequestObjectResult>(await api.Guardar(solicitudV with {Personas=[
                solicitudV.Personas[0],solicitudV.Personas[1] with {Separacion=distinto}]},default));
            Assert.IsType<NoContentResult>(await api.Guardar(solicitudV,default));
            var vistaV=await Pre(new ClaveCarga(tribunal,"C-8-26",1,casoV.VersionOrigen));
            var resumenV=Assert.Single(vistaV.Casos);
            Assert.Null(resumenV.Bloqueo);
            Assert.Equal(2,resumenV.Personas);
            Assert.Equal(13,resumenV.Gestiones);
            Assert.IsType<OkObjectResult>(await api.Confirmar(new(vistaV.Ticket),default));
            db.ChangeTracker.Clear();
            var causaV=await db.Causas.Include(x=>x.Demandados).ThenInclude(x=>x.Avales).SingleAsync(x=>x.Rit=="C-8-26");
            var empresaV=Assert.Single(causaV.Demandados);
            var avalV=Assert.Single(empresaV.Avales);
            Assert.Equal(empresaV.RutRepresentanteLegal,avalV.Rut);
            Assert.Equal(7,await db.Diligencias.CountAsync(x=>EF.Property<Guid?>(x,"PersonaNotificadaId")==avalV.Id));
            Assert.Equal(6,await db.Diligencias.CountAsync(x=>EF.Property<Guid?>(x,"PersonaNotificadaId")==empresaV.Id));
            Assert.Equal(13,await db.Database.SqlQueryRaw<int>("SELECT COUNT(*) AS [Value] FROM dbo.JurigestVinculoHistorico WHERE Rit='C-8-26'").SingleAsync());
        }
        finally
        {
            await db.Database.CloseConnectionAsync();
            if(db.Database.GetDbConnection().Database==nombre) await db.Database.EnsureDeletedAsync();
        }
    }
}
