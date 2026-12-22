using Jurigest.Integration.Tests.Infrastructure;
using System.Net;
using System.Net.Http.Json;

namespace Jurigest.Integration.Tests.Seguridad;

public sealed class AdministracionCatalogosTests
{
    private record Fila(Guid Id,string Nombre,bool Activo,int? Codigo,decimal? Arancel);
    const string Ruta="/api/administracion/catalogos/";

    [Fact]
    public async Task GestionDeCatalogosYProteccionDelHistorial()
    {
        await using var factory=new JurigestApiFactory();
        using var client=factory.CreateClient();
        await SeguridadTestHelper.CrearAdministradorAsync(client);
        var admin=await SeguridadTestHelper.IniciarSesionAsync(client,SeguridadTestHelper.AdminEmail,SeguridadTestHelper.AdminPassword);
        await SeguridadTestHelper.CrearProcuradorAsync(client,admin.Token);
        var otro=await SeguridadTestHelper.IniciarSesionAsync(client,SeguridadTestHelper.ProcuradorEmail,SeguridadTestHelper.ProcuradorPassword);
        using var sinAcceso=await SeguridadTestHelper.EnviarAutorizadoAsync(client,HttpMethod.Get,Ruta+"tipos",otro.Token);
        Assert.Equal(HttpStatusCode.Forbidden,sinAcceso.StatusCode);
        using var intento=await SeguridadTestHelper.EnviarAutorizadoAsync(client,HttpMethod.Post,Ruta+"tipos",otro.Token,new {nombre="Prueba",activo=true});
        Assert.Equal(HttpStatusCode.Forbidden,intento.StatusCode);
        async Task<HttpResponseMessage> Guardar(string grupo,string nombre,int? codigo=null,decimal? arancel=null,Fila? original=null,bool activo=true)
            =>await SeguridadTestHelper.EnviarAutorizadoAsync(client,original==null?HttpMethod.Post:HttpMethod.Put,
                Ruta+grupo+(original==null?"":"/"+original.Id),admin.Token,new {nombre,activo,codigo,arancel,original});
        async Task<Fila> Leer(HttpResponseMessage res)
        {
            Assert.True(res.IsSuccessStatusCode,await res.Content.ReadAsStringAsync());
            return (await res.Content.ReadFromJsonAsync<Fila>())!;
        }
        var tipo=await Leer(await Guardar("tipos","Tipo de prueba"));
        Assert.True(tipo.Codigo>=100);
        foreach(var grupo in new[]{"tribunales","abogados","comunas","receptores","encargadas","realizadas"})
        {
            var codigo=grupo is "encargadas" or "realizadas" ? tipo.Codigo : null;
            decimal? precio=grupo=="realizadas" ? 60000m : null;
            var inicial=await Leer(await Guardar(grupo,"Inicial",codigo,precio));
            Assert.Equal(HttpStatusCode.Conflict,(await Guardar(grupo,"INICIAL",codigo,precio)).StatusCode);
            if(grupo=="realizadas"){
                Assert.Equal(HttpStatusCode.BadRequest,(await Guardar(grupo,"Inicial",codigo,-1,inicial)).StatusCode);
                Assert.Equal(HttpStatusCode.BadRequest,(await Guardar(grupo,"Inicial",codigo,1.5m,inicial)).StatusCode);
                precio=62000;
            }
            var inactivo=await Leer(await Guardar(grupo,"Editado",codigo,precio,inicial,false));
            Assert.False(inactivo.Activo);
            Assert.Equal(HttpStatusCode.Conflict,(await Guardar(grupo,"Obsoleto",codigo,precio,inicial)).StatusCode);
            var final=await Leer(await Guardar(grupo,"Editado",codigo,precio,inactivo));
            Assert.True(final.Activo);
            using var listado=await SeguridadTestHelper.EnviarAutorizadoAsync(client,HttpMethod.Get,Ruta+grupo,admin.Token);
            var registros=await listado.Content.ReadFromJsonAsync<Fila[]>();
            Assert.Contains(final,registros!);
            Assert.Equal(precio,final.Arancel);
        }
        Assert.Equal(HttpStatusCode.Conflict,(await Guardar("tipos",tipo.Nombre,tipo.Codigo,null,tipo,false)).StatusCode);
    }
}
