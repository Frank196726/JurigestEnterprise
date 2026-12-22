using System.Text.RegularExpressions;

namespace Jurigest.Domain.Judicial;

public sealed record IdentidadCarga(string Nombre, string Rut);
public sealed record SeparacionCarga(IdentidadCarga Principal, IdentidadCarga? Representante,
    IdentidadCarga[] Avales, Dictionary<string,int> Destinos)
{
    // 0 = empresa (incluida la actuación por representante), 1..n = posición del aval.
    public bool Cubre(IEnumerable<string> nombres) =>
        Destinos!=null && nombres.ToHashSet(StringComparer.OrdinalIgnoreCase).SetEquals(Destinos.Keys)
        && Destinos.Count==nombres.Distinct(StringComparer.OrdinalIgnoreCase).Count();

    public IdentidadCarga Destino(string nombre)
    {
        var indice=Destinos.Single(x=>string.Equals(x.Key,nombre,StringComparison.OrdinalIgnoreCase)).Value;
        return indice==0 ? Principal : Avales[indice-1];
    }

    [System.Text.Json.Serialization.JsonIgnore]
    public bool RutPendiente => Avales.Append(Principal).Any(p=>string.IsNullOrWhiteSpace(p.Rut)) ||
        (Representante != null && string.IsNullOrWhiteSpace(Representante.Rut));

    internal string? Validar(HashSet<string> ruts, bool permitirRutPendiente)
    {
        if (Avales==null || Destinos is not {Count:>0} || Destinos.Values.Any(i=>i<0 || i>Avales.Length))
            return "Asigna cada texto de origen al demandado principal o a un aval.";
        var partes=Avales.Select((a,i)=>(Persona:a, Rol:$"aval {i+1}"))
            .Prepend((Persona:Principal,Rol:"demandado principal"));
        if (Representante != null) partes = partes.Prepend((Representante, "representante legal"));
        foreach(var (p,rol) in partes)
        {
            if(p==null || string.IsNullOrWhiteSpace(p.Nombre) || p.Nombre.Length>200)
                return $"Completa el nombre de {rol} (máximo 200 caracteres).";
            if(p.Rut==null || !permitirRutPendiente && string.IsNullOrWhiteSpace(p.Rut))
                return $"Completa el RUT de {rol} antes de incorporar.";
            try { CalidadNotificado.Canonico(p.Rut); }
            catch(ArgumentException) { return $"RUT de {rol} inválido. Revisa el dígito verificador o deja el campo vacío para completarlo después."; }
        }
        var rep=CalidadNotificado.Canonico(Representante?.Rut);
        if(rep!=null && rep==CalidadNotificado.Canonico(Principal.Rut))
            return "El representante y la empresa deben tener RUT distintos.";
        foreach(var p in Avales.Prepend(Principal))
        {
            var rut=CalidadNotificado.Canonico(p.Rut);
            if(rut==null) continue;
            if(!ruts.Add(rut)) return "El RUT ya figura en la causa. Revisa los avales y demás notificados.";
            if(Representante != null && rep==rut && !Igual(p.Nombre,Representante.Nombre))
                return "El representante y el aval con el mismo RUT deben tener el mismo nombre.";
        }
        if(Avales.Select(a=>a.Nombre.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=Avales.Length)
            return "Hay nombres de aval repetidos.";
        return null;
    }

    public static bool Igual(string a,string b)=>string.Equals(a.Trim(),b.Trim(),StringComparison.OrdinalIgnoreCase);
    const string Rep=@"\b(?:representante\s+legal\s+de|en\s+representaci[oó]n\s+de)\s+";
    const string Inverso=@"\brepresentad[ao]\s+por\s+";
    const string Aval=@"\b(?:aval(?:ista)?|co\s*deudor[ao]?\s+solidari[ao])\b";
    const string Empresa=@"\b(?:E\.?\s*I\.?\s*R\.?\s*L|SpA|Ltda|S\.?\s*A)\b";
    static bool Hay(string texto,string patron)=>Regex.IsMatch(texto,patron,RegexOptions.IgnoreCase);
    public static bool Requiere(string[] textos)
    {
        var todo=string.Join(" / ",textos);
        return Hay(todo,Rep) || Hay(todo,Inverso) ||
            Hay(todo,Aval) && (textos.Length>1 || Hay(todo,Empresa) || Hay(todo,@"\bdeudor[a]? principal\b"));
    }

    static string Limpio(string texto)=>Regex.Split(texto,
        @"(?i)\b(?:en\s+(?:su\s+)?calidad\s+de|deudor[a]?\s+principal|representante\s+legal|en\s+representaci[oó]n|avalista|codeudor[a]?\s+solidari[ao])\b")[0].Trim(' ', ',', ';', '-');

    public static SeparacionCarga Sugerir(string[] textos,string caratula)
    {
        string empresa="", representante="";
        var avales=new List<string>();
        var destinos=new Dictionary<string,int>();
        foreach(var texto in textos)
        {
            destinos[texto]=-1;
            var partes=Regex.Split(texto,@"\s*[/;]\s*");
            foreach(var parte in partes)
            {
                var rep=Regex.Split(parte,Rep,RegexOptions.IgnoreCase);
                var inversa=Regex.Split(parte,Inverso,RegexOptions.IgnoreCase);
                if(rep.Length==2) {representante=Limpio(rep[0]); empresa=Limpio(rep[1]);}
                else if(inversa.Length==2) {empresa=Limpio(inversa[0]); representante=Limpio(inversa[1]);}
                else if(Hay(parte,Aval))
                {
                    var nombre=Limpio(parte);
                    int pos=avales.FindIndex(x=>Igual(x,nombre));
                    if(pos<0){pos=avales.Count;avales.Add(nombre);}
                    if(partes.Length==1) destinos[texto]=pos+1;
                    continue;
                }
                else if(Hay(parte,Empresa)) empresa=Limpio(parte);
                else continue;
                if(partes.Length==1 && !Hay(parte,Aval)) destinos[texto]=0;
            }
        }
        if(empresa=="" && caratula.Contains('/') && Hay(caratula.Split('/').Last(),Empresa))
            empresa=caratula.Split('/').Last().Trim();
        if (textos.Length == 1 && empresa == "" && representante == "" && avales.Count == 0 &&
            !Requiere(textos) && !Hay(textos[0],Empresa) && !textos[0].Contains('/') && !textos[0].Contains(';'))
        {
            destinos[textos[0]] = 0;
            return new(new(Limpio(textos[0]),""), null, [], destinos);
        }
        return new(new(empresa,""),new(representante,""),avales.Select(n=>new IdentidadCarga(n,"")).ToArray(),destinos);
    }
}
