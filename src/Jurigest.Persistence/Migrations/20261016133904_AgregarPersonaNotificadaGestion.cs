using Jurigest.Persistence.Context;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Jurigest.Persistence.Migrations;

// Reconstruida a partir del esquema SQL y del historial de la base existente.
[DbContext(typeof(JurigestDbContext))]
[Migration("20261016133904_AgregarPersonaNotificadaGestion")]
public partial class AgregarPersonaNotificadaGestion : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "NombreNotificado", table: "Diligencias",
            type: "nvarchar(200)", maxLength: 200, nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "PersonaNotificadaId", table: "Diligencias",
            type: "uniqueidentifier", nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "RutNotificado", table: "Diligencias",
            type: "nvarchar(20)", maxLength: 20, nullable: true);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            IF EXISTS (SELECT 1 FROM [Diligencias] WITH (TABLOCKX, HOLDLOCK)
                       WHERE [NombreNotificado] IS NOT NULL
                          OR [PersonaNotificadaId] IS NOT NULL
                          OR [RutNotificado] IS NOT NULL)
                THROW 51000, 'No se puede revertir la migración con datos de notificación.', 1;
            """);

        migrationBuilder.DropColumn(name: "NombreNotificado", table: "Diligencias");
        migrationBuilder.DropColumn(name: "PersonaNotificadaId", table: "Diligencias");
        migrationBuilder.DropColumn(name: "RutNotificado", table: "Diligencias");
    }
}
