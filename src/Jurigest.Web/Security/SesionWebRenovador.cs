using System.Net;

namespace Jurigest.Web.Security;

public interface ISesionWebRenovador
{
    /// <summary>
    /// Devuelve la sesión con un access token vigente, renovándolo con el refresh token
    /// si está por vencer. Devuelve null si la sesión no existe, expiró o fue revocada.
    /// </summary>
    Task<SesionWeb?> ObtenerVigenteAsync(
        string identificador,
        CancellationToken cancellationToken);
}

public sealed class SesionWebRenovador : ISesionWebRenovador
{
    private static readonly TimeSpan Margen = TimeSpan.FromSeconds(60);

    // Un bloqueo por "franja" de sesiones: evita dos refresh simultáneos de la misma
    // sesión (el segundo se tomaría como reutilización y cerraría todas las sesiones)
    // sin acumular un semáforo por sesión.
    private readonly SemaphoreSlim[] _bloqueos =
        Enumerable.Range(0, 64).Select(_ => new SemaphoreSlim(1, 1)).ToArray();

    private readonly ISesionWebStore _store;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ILogger<SesionWebRenovador> _logger;

    public SesionWebRenovador(
        ISesionWebStore store,
        IHttpClientFactory httpClientFactory,
        ILogger<SesionWebRenovador> logger)
    {
        _store = store;
        _httpClientFactory = httpClientFactory;
        _logger = logger;
    }

    public async Task<SesionWeb?> ObtenerVigenteAsync(
        string identificador,
        CancellationToken cancellationToken)
    {
        var sesion = _store.Obtener(identificador);

        if (sesion is null || sesion.RefreshTokenExpiresAtUtc <= DateTime.UtcNow)
            return null;

        if (!NecesitaRenovacion(sesion))
            return sesion;

        var bloqueo = _bloqueos[
            (uint)StringComparer.Ordinal.GetHashCode(identificador) % (uint)_bloqueos.Length];

        await bloqueo.WaitAsync(cancellationToken);

        try
        {
            // Otra solicitud pudo renovar mientras esperábamos el bloqueo.
            sesion = _store.Obtener(identificador);

            if (sesion is null || sesion.RefreshTokenExpiresAtUtc <= DateTime.UtcNow)
                return null;

            if (!NecesitaRenovacion(sesion))
                return sesion;

            return await RenovarAsync(identificador, sesion);
        }
        finally
        {
            bloqueo.Release();
        }
    }

    private static bool NecesitaRenovacion(SesionWeb sesion) =>
        sesion.ExpiresAtUtc <= DateTime.UtcNow.Add(Margen);

    private async Task<SesionWeb?> RenovarAsync(
        string identificador,
        SesionWeb sesion)
    {
        try
        {
            var client = _httpClientFactory.CreateClient("JurigestApi");

            // Sin token de cancelación de la solicitud: si la API ya rotó el refresh token,
            // hay que guardar el nuevo o la siguiente renovación parecería una reutilización.
            using var response = await client.PostAsJsonAsync(
                "/api/seguridad/refresh",
                new { refreshToken = sesion.RefreshToken },
                CancellationToken.None);

            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.BadRequest)
            {
                _store.Eliminar(identificador);
                return null;
            }

            if (!response.IsSuccessStatusCode)
            {
                _logger.LogWarning(
                    "La API respondió {Estado} al renovar la sesión web.",
                    (int)response.StatusCode);
                return sesion;
            }

            var nueva = await response.Content.ReadFromJsonAsync<RenovarSesionApiResponse>(
                CancellationToken.None);

            if (nueva is null)
                return sesion;

            var actualizada = sesion with
            {
                AccessToken = nueva.AccessToken,
                ExpiresAtUtc = nueva.ExpiresAtUtc,
                RefreshToken = nueva.RefreshToken,
                RefreshTokenExpiresAtUtc = nueva.RefreshTokenExpiresAtUtc
            };

            _store.Actualizar(identificador, actualizada);

            return actualizada;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            // Falla transitoria de red: se conserva la sesión; la llamada a la API fallará
            // con 401 si el access token ya venció y el usuario puede reintentar.
            _logger.LogWarning(ex, "No se pudo renovar la sesión web.");
            return sesion;
        }
    }

    private sealed record RenovarSesionApiResponse(
        string AccessToken,
        DateTime ExpiresAtUtc,
        string RefreshToken,
        DateTime RefreshTokenExpiresAtUtc);
}
