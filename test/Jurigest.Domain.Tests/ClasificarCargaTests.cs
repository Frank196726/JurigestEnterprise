using Jurigest.Domain.Judicial;
namespace Jurigest.Domain.Tests;

public class ClasificarCargaTests
{
    [Theory]
    [InlineData("Pendiente","Pendiente",true)]
    [InlineData("Principal","Demandado",true)]
    [InlineData("Principal","Aval",true)]
    [InlineData("Principal","Principal",false)]
    [InlineData("Otro","Aval",false)]
    [InlineData("Pendiente","Demandado",false)]
    [InlineData("Otro","Pendiente",true)]
    [InlineData("Principal","Desconocido",false)]
    public void CompruebaCalidades(string a,string b,bool valida)
    {
        var c = new ClasificarCarga(Guid.NewGuid(),"C-1-26",1,0,[new("1",a),new("2",b)]);
        Assert.Equal(valida,c.Validar(["1","2"]) is null);
    }

    [Fact]
    public void AdmiteVariosAvalesYRechazaCambiosDeIdentidad()
    {
        var c = new ClasificarCarga(Guid.NewGuid(),"C-2-26",1,0,[new("1","Principal"),new("2","Aval"),new("3","Aval")]);
        Assert.Null(c.Validar(["3","2","1"]));
        Assert.NotNull(c.Validar(["1","2","4"]));
        Assert.NotNull(c.Validar(["1","2","3","4"]));
        c.Personas[2]=c.Personas[1];
        Assert.NotNull(c.Validar(["1","2"]));
    }

    [Theory]
    [InlineData("12.345.678-5", true)]
    [InlineData("11111111-1", true)]
    [InlineData("22.222.222-2", true)]
    [InlineData("33333333-3", false)]
    [InlineData("12345678-9", false)]
    public void RepresentacionIndependiente(string representante, bool valida)
    {
        var c=new ClasificarCarga(Guid.NewGuid(),"C-2-26",1,0,[
            new("333333333","Principal","Juridica","Persona de prueba",representante),
            new("123456785","Aval","Natural"),new("111111111","Otro")]);
        Assert.Equal(valida,c.Validar(c.Personas.Select(x=>x.Rut))==null);
        var json=System.Text.Json.JsonSerializer.Serialize(c.Personas);
        Assert.Equal(c.Personas,System.Text.Json.JsonSerializer.Deserialize<CalidadNotificado[]>(json));
    }
    [Fact]
    public void AvalNoImplicaRepresentante()
    {
        var parte=System.Text.Json.JsonSerializer.Deserialize<CalidadNotificado>(
            """{"Rut":"123456785","Calidad":"Aval"}""");
        Assert.Null(parte!.RutRepresentante);
        Assert.Null(parte.Representante);
    }
}
