using PsicoSaaS.Application.Common;
using PsicoSaaS.Domain.Entities;
using PsicoSaaS.Domain.Enums;

namespace PsicoSaaS.Application.WhatsApp;

/// <summary>Dados administrativos necessários para compor o lembrete (nunca conteúdo clínico).</summary>
public sealed record ChargeReminderSource(
    Guid ChargeId,
    Guid PatientId,
    bool ChargeIsOpen,
    decimal Balance,
    DateOnly DueDate,
    DateTime AppointmentStartsAtUtc,
    AppointmentStatus AppointmentStatus,
    string PatientName,
    string PatientPhone,
    string OrganizationName,
    string? PaymentInstructions);

public interface IWhatsAppMessageRepository
{
    void Add(WhatsAppMessage message);

    /// <summary>Mensagem da organização ativa, para alteração (de outra organização = inexistente).</summary>
    Task<WhatsAppMessage?> FindAsync(Guid messageId, CancellationToken cancellationToken);
}

public interface IWhatsAppQueries
{
    Task<ChargeReminderSource?> GetReminderSourceAsync(Guid chargeId, CancellationToken cancellationToken);

    /// <summary>
    /// Há lembrete da cobrança com exatamente este texto, criado desde <paramref name="sinceUtc"/>, que conta como
    /// gerado (simulado ou enviado ao provedor; falhas e descartados não contam)?
    /// </summary>
    Task<bool> HasRecentReminderAsync(Guid chargeId, string body, DateTime sinceUtc, CancellationToken cancellationToken);

    Task<WhatsAppMessageDto?> GetMessageAsync(Guid messageId, CancellationToken cancellationToken);

    Task<PagedResult<WhatsAppMessageDto>> ListAsync(WhatsAppMessageQuery query, CancellationToken cancellationToken);
}

/// <summary>Organização ativa, para leitura e alteração das configurações.</summary>
public interface IOrganizationSettingsStore
{
    Task<Organization> GetAsync(Guid organizationId, bool forUpdate, CancellationToken cancellationToken);
}
