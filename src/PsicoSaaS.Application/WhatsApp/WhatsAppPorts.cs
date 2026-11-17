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
}

public interface IWhatsAppQueries
{
    Task<ChargeReminderSource?> GetReminderSourceAsync(Guid chargeId, CancellationToken cancellationToken);

    Task<WhatsAppMessageDto?> GetMessageAsync(Guid messageId, CancellationToken cancellationToken);

    Task<PagedResult<WhatsAppMessageDto>> ListAsync(WhatsAppMessageQuery query, CancellationToken cancellationToken);
}

/// <summary>Organização ativa, para leitura e alteração das configurações.</summary>
public interface IOrganizationSettingsStore
{
    Task<Organization> GetAsync(Guid organizationId, bool forUpdate, CancellationToken cancellationToken);
}
