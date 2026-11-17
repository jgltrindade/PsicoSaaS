using System.Globalization;
using System.Text;
using Microsoft.Extensions.Logging;
using PsicoSaaS.Application.Abstractions;
using PsicoSaaS.Infrastructure.LocalData;

namespace PsicoSaaS.Infrastructure.Email;

/// <summary>
/// Caixa de saída local para desenvolvimento: grava cada e-mail como arquivo .txt na pasta de dados
/// locais (fora do repositório). Os links têm segredos de curta duração, por isso só o nome do
/// arquivo e o assunto vão para o log.
/// </summary>
public sealed partial class DevOutboxEmailDelivery(LocalDataPaths paths, TimeProvider timeProvider, ILogger<DevOutboxEmailDelivery> logger) : IEmailDelivery
{
    public async Task SendAsync(EmailMessage message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);
        Directory.CreateDirectory(paths.Outbox);

        var fileName = string.Create(CultureInfo.InvariantCulture,
            $"{timeProvider.GetUtcNow():yyyyMMdd-HHmmss}-{Guid.NewGuid():N}.txt");
        var content = new StringBuilder()
            .AppendLine(CultureInfo.InvariantCulture, $"Para: {message.To}")
            .AppendLine(CultureInfo.InvariantCulture, $"Assunto: {message.Subject}")
            .AppendLine()
            .AppendLine(message.Body)
            .AppendLine()
            .AppendLine("[Mensagem simulada: caixa de saída local de desenvolvimento, nada foi enviado.]")
            .ToString();

        await File.WriteAllTextAsync(Path.Combine(paths.Outbox, fileName), content, Encoding.UTF8, cancellationToken);
        LogWritten(logger, message.Subject, fileName);
    }

    [LoggerMessage(EventId = 2110, Level = LogLevel.Information,
        Message = "E-mail simulado \"{Subject}\" gravado na caixa de saída local: {FileName}.")]
    private static partial void LogWritten(ILogger logger, string subject, string fileName);
}

/// <summary>Sem provedor de e-mail configurado: nada é entregue (links com token são descartados).</summary>
public sealed partial class DisabledEmailDelivery(ILogger<DisabledEmailDelivery> logger) : IEmailDelivery
{
    public Task SendAsync(EmailMessage message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);
        LogDisabled(logger, message.Subject);
        return Task.CompletedTask;
    }

    [LoggerMessage(EventId = 2111, Level = LogLevel.Warning,
        Message = "E-mail \"{Subject}\" não entregue: nenhuma entrega configurada (Email:Delivery = None).")]
    private static partial void LogDisabled(ILogger logger, string subject);
}
