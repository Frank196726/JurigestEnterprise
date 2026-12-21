using Jurigest.Domain.Judicial.Catalogos;
using Jurigest.Domain.Judicial.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Jurigest.Persistence.Configurations;

public sealed class DiligenciaConfiguration : IEntityTypeConfiguration<Diligencia>
{
    public void Configure(EntityTypeBuilder<Diligencia> builder)
    {
        builder.ToTable("Diligencias");

        builder.HasKey(x => x.Id);

        // Conservar los datos históricos sin exponerlos en los contratos de la API.
        builder.Property<string>("NombreNotificado").HasMaxLength(200).IsRequired(false);
        builder.Property<Guid?>("PersonaNotificadaId");
        builder.Property<string>("RutNotificado").HasMaxLength(20).IsRequired(false);

        builder.Property(x => x.Descripcion)
            .IsRequired();

        builder.Property(x => x.Tipo)
            .HasConversion<int>();

        builder.Property(x => x.Estado)
            .HasConversion<int>();

        builder.Property(x => x.Latitud)
            .HasPrecision(9, 6);

        builder.Property(x => x.Longitud)
            .HasPrecision(10, 6);

        builder.Property(x => x.Resultado)
            .HasConversion<int>()
            .IsRequired();

        builder.Property(x => x.ResultadoDetalle)
            .HasMaxLength(500)
            .IsRequired(false);

        builder.Property(x => x.DiligenciaRealizadaId)
            .IsRequired(false);

        builder.Property(x => x.DiligenciaRealizada)
            .HasMaxLength(200)
            .IsRequired(false);

        builder.HasIndex(x => x.DiligenciaRealizadaId);

        builder.HasOne<ReceptorJudicialCatalogo>()
            .WithMany()
            .HasForeignKey(x => x.ReceptorJudicialId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(x => x.ReceptorJudicialId);

        builder.Property(x => x.Estampe)
            .HasMaxLength(8000)
            .IsRequired(false);

        builder.Property(x => x.FechaGestion)
        .IsRequired(false);
    }
}
