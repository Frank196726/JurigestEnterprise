namespace Jurigest.Domain.Judicial;

public static class PropuestaCarga
{
    // Solo para revisión humana. La carátula por sí sola no determina la calidad.
    public static bool Candidata(CasoCarga c)
    {
        if (c.Revision != 0 || c.Existente || c.CambioOrigen || c.IncorporadaId.HasValue ||
            c.AccionRequerida || c.TribunalId == Guid.Empty || string.IsNullOrWhiteSpace(c.Rit) ||
            c.Caratulas.Length != 1 || c.Personas.Length != 1) return false;
        var p = c.Personas[0];
        if (p.Calidad != "Pendiente" || p.Separacion != null || p.Nombres.Length != 1 ||
            p.Representante != null || p.Tipo != null || p.RutRepresentante != null ||
            SeparacionCarga.Requiere(p.Nombres)) return false;
        var partes = c.Caratulas[0].Split('/');
        if (partes.Length != 2 || string.IsNullOrWhiteSpace(partes[0])) return false;
        var nombre = p.Nombres[0].ToUpperInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (nombre.Length is < 3 or > 6 || nombre.Any(x => !x.All(char.IsLetter) ||
            x is "AVAL" or "AVALISTA" or "DEUDOR" or "CODEUDOR" or "REPRESENTANTE" or
                "SPA" or "LTDA" or "LIMITADA" or "EIRL" or "SOCIEDAD" or "COMERCIAL" or "SIN")) return false;
        if (nombre[^2].Length < 3 || !nombre[^2].Equals(partes[1].Trim(), StringComparison.OrdinalIgnoreCase)) return false;
        try
        {
            var rut = CalidadNotificado.Canonico(p.Rut);
            return rut != null && int.TryParse(rut.Split('-')[0],out var numero) && numero is > 0 and < 50000000;
        }
        catch (ArgumentException) { return false; }
    }
}