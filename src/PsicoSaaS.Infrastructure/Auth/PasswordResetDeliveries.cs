using System.Globalization;
using System.Text;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PsicoSaaS.Application.Auth;

namespace PsicoSaaS.Infrastructure.Auth;

/// <summary>
/// Caixa de saída local para desenvolvimento: grava cada "e-mail" de redefinição como arquivo .txt.
/// A pasta fica sob <c>App_Data</c> (ignorada pelo Git). O link é um segredo de curta duração e
/// por isso não é registrado em log; só o nome do arquivo é.
/// </summary>
public sealed partial class DevOutboxPasswordResetDelivery : IPasswordResetDelivery
{
    private readonly string _outboxPath;
    private readonly ILogger<DevOutboxPasswordResetDelivery> _logger;

    public DevOutboxPasswordResetDelivery(IOptions<PasswordResetOptions> options, IHostEnvironment environment, ILogger<DevOutboxPasswordResetDelivery> logger)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(environment);
        var path = options.Value.OutboxPath;
        _outboxPath = Path.GetFullPath(Path.IsPathRooted(path) ? path : Path.Combine(environment.ContentRootPath, path));
        _logger = logger;
    }

    public async Task DeliverAsync(PasswordResetMessage message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);
        Directory.CreateDirectory(_outboxPath);

        var fileName = string.Create(CultureInfo.InvariantCulture,
            $"{DateTime.UtcNow:yyyyMMdd-HHmmss}-redefinicao-senha-{Guid.NewGuid():N}.txt");
        var body = new StringBuilder()
            .AppendLine(CultureInfo.InvariantCulture, $"Para: {message.Email}")
            .AppendLine("Assunto: Redefinição de senha - PsicoSaaS")
            .AppendLine()
            .AppendLine(CultureInfo.InvariantCulture, $"Olá, {message.FullName}.")
            .AppendLine()
            .AppendLine("Recebemos um pedido para redefinir sua senha. Abra o link abaixo para escolher uma nova senha:")
            .AppendLine(message.ResetLink.ToString())
            .AppendLine()
            .AppendLine(CultureInfo.InvariantCulture, $"O link expira em {message.ExpiresAtUtc:yyyy-MM-dd HH:mm} (UTC) e só pode ser usado uma vez.")
            .AppendLine("Se você não fez esse pedido, ignore esta mensagem.")
            .AppendLine()
            .AppendLine("[Mensagem simulada: caixa de saída local de desenvolvimento, nada foi enviado.]")
            .ToString();

        await File.WriteAllTextAsync(Path.Combine(_outboxPath, fileName), body, Encoding.UTF8, cancellationToken);
        LogWritten(_logger, fileName);
    }

    [LoggerMessage(EventId = 2110, Level = LogLevel.Information,
        Message = "E-mail simulado de redefinição de senha gravado na caixa de saída local: {FileName}.")]
    private static partial void LogWritten(ILogger logger, string fileName);
}

/// <summary>Sem provedor de e-mail configurado: nada é entregue (o token é descartado).</summary>
public sealed partial class DisabledPasswordResetDelivery(ILogger<DisabledPasswordResetDelivery> logger) : IPasswordResetDelivery
{
    public Task DeliverAsync(PasswordResetMessage message, CancellationToken cancellationToken)
    {
        LogDisabled(logger);
        return Task.CompletedTask;
    }

    [LoggerMessage(EventId = 2111, Level = LogLevel.Warning,
        Message = "Redefinição de senha solicitada, mas nenhuma entrega está configurada (PasswordReset:Delivery = None).")]
    private static partial void LogDisabled(ILogger logger);
}
