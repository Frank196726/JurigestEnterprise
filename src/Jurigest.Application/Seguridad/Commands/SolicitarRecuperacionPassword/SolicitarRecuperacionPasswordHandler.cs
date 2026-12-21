using Jurigest.Application.Abstractions.Notifications;
using Jurigest.Application.Abstractions.Persistence;
using Jurigest.Application.Abstractions.Security;
using Jurigest.Domain.Seguridad.Entities;
using MediatR;
using Microsoft.Extensions.Logging;

namespace Jurigest.Application.Seguridad.Commands.SolicitarRecuperacionPassword;

public sealed class SolicitarRecuperacionPasswordHandler
    : IRequestHandler<
        SolicitarRecuperacionPasswordCommand,
        SolicitarRecuperacionPasswordResponse?>
{
    private static readonly TimeSpan Vigencia =
        TimeSpan.FromMinutes(30);

    private readonly IUsuarioRepository _usuarioRepository;

    private readonly ITokenRecuperacionPasswordRepository
        _tokenRepository;

    private readonly ITokenRecuperacionPasswordService
        _tokenService;

    private readonly IAuditoriaSeguridadRepository
        _auditoriaRepository;

    private readonly IRecuperacionPasswordNotifier
        _notifier;

    private readonly ILogger<SolicitarRecuperacionPasswordHandler>
        _logger;

    public SolicitarRecuperacionPasswordHandler(
        IUsuarioRepository usuarioRepository,
        ITokenRecuperacionPasswordRepository tokenRepository,
        ITokenRecuperacionPasswordService tokenService,
        IAuditoriaSeguridadRepository auditoriaRepository,
        IRecuperacionPasswordNotifier notifier,
        ILogger<SolicitarRecuperacionPasswordHandler> logger)
    {
        _usuarioRepository = usuarioRepository;
        _tokenRepository = tokenRepository;
        _tokenService = tokenService;
        _auditoriaRepository = auditoriaRepository;
        _notifier = notifier;
        _logger = logger;
    }

    public async Task<SolicitarRecuperacionPasswordResponse?>
        Handle(
            SolicitarRecuperacionPasswordCommand request,
            CancellationToken cancellationToken)
    {
        var usuario =
            await _usuarioRepository.GetByEmailAsync(
                request.Email,
                cancellationToken);

        if (usuario is null || !usuario.Activo)
            return null;

        var tokenOriginal =
            _tokenService.GenerarToken();

        var tokenHash =
            _tokenService.CalcularHash(tokenOriginal);

        var fechaUtc = DateTime.UtcNow;
        var expiraUtc = fechaUtc.Add(Vigencia);

        var token = new TokenRecuperacionPassword(
            Guid.NewGuid(),
            usuario.Id,
            tokenHash,
            fechaUtc,
            expiraUtc);

        await _tokenRepository.ReplaceActiveAsync(
            token,
            fechaUtc,
            cancellationToken);

        var auditoria = new AuditoriaSeguridad(
            Guid.NewGuid(),
            null,
            "RecuperacionPasswordSolicitada",
            usuario.Id,
            "Se genero un token de recuperacion " +
            "con vigencia de 30 minutos.",
            Limitar(request.DireccionIp, 45));

        await _auditoriaRepository.AddAsync(
            auditoria,
            cancellationToken);

        try
        {
            await _notifier.EnviarAsync(
                usuario.Email,
                tokenOriginal,
                expiraUtc,
                cancellationToken);
        }
        catch (Exception ex)
            when (ex is not OperationCanceledException)
        {
            // Un fallo de SMTP no debe distinguir cuentas existentes de inexistentes:
            // se registra y la respuesta HTTP sigue siendo la misma.
            _logger.LogError(
                ex,
                "No se pudo enviar el correo de recuperación al usuario {UsuarioId}.",
                usuario.Id);
        }

        return new SolicitarRecuperacionPasswordResponse(
            tokenOriginal,
            expiraUtc);
    }

    private static string? Limitar(
        string? valor,
        int maximo)
    {
        if (string.IsNullOrWhiteSpace(valor))
            return null;

        var normalizado = valor.Trim();

        return normalizado.Length <= maximo
            ? normalizado
            : normalizado[..maximo];
    }
}