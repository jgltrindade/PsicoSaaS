using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using PsicoSaaS.Application.Abstractions;
using PsicoSaaS.Application.Auditing;
using PsicoSaaS.Domain.Entities;
using PsicoSaaS.Infrastructure.Auth;
using PsicoSaaS.Infrastructure.Persistence;

namespace PsicoSaaS.Infrastructure.Auditing;

/// <summary>
/// Grava em um escopo (e <c>DbContext</c>) próprio: não arrasta alterações pendentes da requisição e
/// sobrevive ao rollback/erro dela. O IP vem mascarado de <see cref="IClientContext"/>.
/// </summary>
public sealed partial class SecurityEventRecorder(
    IServiceScopeFactory scopeFactory,
    IClientContext client,
    TimeProvider timeProvider,
    ILogger<SecurityEventRecorder> logger) : ISecurityEventRecorder
{
    public async Task RecordAsync(SecurityEventEntry entry, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entry);
        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.SecurityEvents.Add(new SecurityEvent(
                entry.EventType,
                timeProvider.GetUtcNow().UtcDateTime,
                entry.UserId,
                entry.OrganizationId,
                entry.Email,
                ClientInfo.MaskIp(client.IpAddress),
                entry.Details));

            // Sem o token da requisição: um cancelamento do cliente não deve apagar a trilha.
            await db.SaveChangesAsync(CancellationToken.None);
        }
#pragma warning disable CA1031 // Auditoria nunca derruba a requisição; a falha fica no log técnico.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            LogRecordFailed(logger, entry.EventType, ex.GetType().Name);
        }
    }

    [LoggerMessage(EventId = 6001, Level = LogLevel.Error, Message = "Falha ao gravar evento de segurança {EventType} ({ExceptionType}).")]
    private static partial void LogRecordFailed(ILogger logger, string eventType, string exceptionType);
}

/// <summary>Sem requisição HTTP (linha de comando, seed): nenhum dado de cliente.</summary>
public sealed class NullClientContext : IClientContext
{
    public string? IpAddress => null;

    public string? UserAgent => null;

    public Guid? SessionId => null;
}
