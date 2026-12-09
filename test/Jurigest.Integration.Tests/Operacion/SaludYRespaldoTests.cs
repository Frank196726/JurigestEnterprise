using Jurigest.Integration.Tests.Infrastructure;
using Jurigest.Persistence.Context;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using System.Net;
namespace Jurigest.Integration.Tests.Operacion;

public sealed class SaludYRespaldoTests
{
    [Fact] public async Task Salud_EstaDisponibleSinAutenticacion() { await using var f = new JurigestApiFactory(); using var c = f.CreateClient(); Assert.Equal(HttpStatusCode.OK, (await c.GetAsync("/health/live")).StatusCode); Assert.Equal(HttpStatusCode.OK, (await c.GetAsync("/health/ready")).StatusCode); }
    [Fact] public async Task Respaldo_RequiereAdministradorYGeneraJson() { await using var f = new JurigestApiFactory(); using var c = f.CreateClient(); Assert.Equal(HttpStatusCode.Unauthorized, (await c.GetAsync("/api/operacion/respaldo-judicial")).StatusCode); await SeguridadTestHelper.CrearAdministradorAsync(c); var a = await SeguridadTestHelper.IniciarSesionAsync(c, SeguridadTestHelper.AdminEmail, SeguridadTestHelper.AdminPassword); using var r = await SeguridadTestHelper.EnviarAutorizadoAsync(c, HttpMethod.Get, "/api/operacion/respaldo-judicial", a.Token); r.EnsureSuccessStatusCode(); Assert.Equal("application/json", r.Content.Headers.ContentType?.MediaType); Assert.Contains("attachment", r.Content.Headers.ContentDisposition?.DispositionType); Assert.Contains("causas", await r.Content.ReadAsStringAsync()); }

    [Fact]
    public async Task Exportacion_SeDeclaraParcialYQuedaAuditada()
    {
        await using var f = new JurigestApiFactory();
        using var c = f.CreateClient();
        await SeguridadTestHelper.CrearAdministradorAsync(c);
        var a = await SeguridadTestHelper.IniciarSesionAsync(c, SeguridadTestHelper.AdminEmail, SeguridadTestHelper.AdminPassword);

        using var r = await SeguridadTestHelper.EnviarAutorizadoAsync(c, HttpMethod.Get, "/api/operacion/respaldo-judicial", a.Token);
        r.EnsureSuccessStatusCode();
        Assert.Contains("exportacion-parcial", await r.Content.ReadAsStringAsync());
        Assert.StartsWith("jurigest-exportacion-judicial-", r.Content.Headers.ContentDisposition?.FileNameStar ?? r.Content.Headers.ContentDisposition?.FileName?.Trim('"'));

        using var scope = f.Services.CreateScope();
        var auditorias = await scope.ServiceProvider.GetRequiredService<JurigestDbContext>()
            .AuditoriasSeguridad.AsNoTracking()
            .Where(x => x.Accion == "ExportacionJudicialDescargada")
            .ToListAsync();
        var auditoria = Assert.Single(auditorias);
        Assert.Equal(a.UsuarioId, auditoria.UsuarioActorId);
    }
}
