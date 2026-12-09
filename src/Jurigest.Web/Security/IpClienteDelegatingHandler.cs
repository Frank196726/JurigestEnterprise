namespace Jurigest.Web.Security;

/// <summary>
/// Reenvía a la API la IP real del cliente (ya resuelta por ForwardedHeaders en la Web)
/// para que el límite de intentos y la auditoría no vean siempre la IP del servidor Web.
/// </summary>
public sealed class IpClienteDelegatingHandler : DelegatingHandler
{
    private const string Cabecera = "X-Forwarded-For";

    private readonly IHttpContextAccessor _httpContextAccessor;

    public IpClienteDelegatingHandler(IHttpContextAccessor httpContextAccessor)
    {
        _httpContextAccessor = httpContextAccessor;
    }

    protected override Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        var ip = _httpContextAccessor.HttpContext?.Connection.RemoteIpAddress;

        if (ip is not null && !request.Headers.Contains(Cabecera))
        {
            request.Headers.TryAddWithoutValidation(Cabecera, ip.ToString());
        }

        return base.SendAsync(request, cancellationToken);
    }
}
