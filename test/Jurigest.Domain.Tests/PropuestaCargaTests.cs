using Xunit;
using Jurigest.Domain.Judicial;

namespace Jurigest.Domain.Tests;

public class PropuestaCargaTests
{
    static CasoCarga Caso() => new(Guid.NewGuid(),"C-1-26","Tribunal",["Banco / Pérez"],1,0,false,false,
        [new("123456785",["Ana Pérez Díaz"],"Pendiente")]);

    [Fact]
    public void SoloProponeCoincidenciasSimplesSinRevision()
    {
        var c=Caso();
        Assert.True(PropuestaCarga.Candidata(c));
        Assert.False(c.PuedePrevisualizar());
        Assert.False(PropuestaCarga.Candidata(c with { Revision=1 }));
        Assert.False(PropuestaCarga.Candidata(c with { IncorporadaId=Guid.NewGuid() }));
        Assert.False(PropuestaCarga.Candidata(c with { Existente=true }));
        Assert.False(PropuestaCarga.Candidata(c with { CambioOrigen=true }));
        Assert.False(PropuestaCarga.Candidata(c with { Personas=[c.Personas[0],c.Personas[0]] }));
        Assert.False(PropuestaCarga.Candidata(c with { Caratulas=["Banco / Díaz"] }));
        Assert.False(PropuestaCarga.Candidata(c with { Personas=[c.Personas[0] with {Rut="123456780"}] }));
        Assert.False(PropuestaCarga.Candidata(c with { Personas=[c.Personas[0] with {Nombres=["Avalista Ana Pérez Díaz"]}] }));
    }
}