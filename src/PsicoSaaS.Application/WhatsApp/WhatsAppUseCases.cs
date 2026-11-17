using PsicoSaaS.Application.Abstractions;
using PsicoSaaS.Application.Appointments;
using PsicoSaaS.Application.Authorization;
using PsicoSaaS.Application.Common;
using PsicoSaaS.Domain.Entities;
using PsicoSaaS.Domain.Enums;
using PsicoSaaS.Domain.Exceptions;

namespace PsicoSaaS.Application.WhatsApp;

/// <summary>
/// Lembretes de cobrança por WhatsApp (fase 2 da ADR-027). O registro é gravado antes do envio (trilha mesmo em
/// falha) e atualizado com o resultado do provedor. Em Demo, nada sai do ambiente: gera-se o link wa.me para o
/// usuário abrir e enviar manualmente. A mensagem só contém dados administrativos.
/// </summary>
public sealed class WhatsAppUseCases(
    IWhatsAppMessageRepository messages,
    IWhatsAppQueries queries,
    IWhatsAppGateway gateway,
    IUnitOfWork unitOfWork,
    ITenantContext tenantContext,
    IAuditLogger auditLogger,
    TimeProvider timeProvider) : IWhatsAppService
{
    /// <summary>Janela em que um lembrete com o mesmo texto não é gerado de novo para a mesma cobrança.</summary>
    public static readonly TimeSpan DuplicateWindow = TimeSpan.FromHours(24);

    public WhatsAppProvider ActiveProvider => gateway.Provider;

    public async Task<WhatsAppMessageDto> SendChargeReminderAsync(Guid chargeId, CancellationToken cancellationToken)
    {
        var tenant = EnsureFinanceAccess();
        var source = await queries.GetReminderSourceAsync(chargeId, cancellationToken)
            ?? throw new NotFoundException("Cobrança não encontrada.");

        if (!source.ChargeIsOpen || source.Balance <= 0)
        {
            throw new BusinessRuleException("whatsapp.charge-closed", "Só é possível enviar lembrete de cobrança com saldo em aberto.");
        }

        // Defesa em profundidade: cancelar a consulta já cancela a cobrança pendente, mas dados antigos ou
        // cobranças com pagamento nunca devem gerar lembrete de uma sessão cancelada.
        if (source.AppointmentStatus == AppointmentStatus.Cancelled)
        {
            throw new BusinessRuleException("whatsapp.appointment-cancelled", "A consulta desta cobrança foi cancelada: não envie lembrete. Ajuste a cobrança no financeiro.");
        }

        var (body, parameters) = ChargeMessageComposer.Compose(new ChargeMessageData(
            source.PatientName,
            source.OrganizationName,
            BusinessCalendar.ToLocalDate(source.AppointmentStartsAtUtc),
            source.Balance,
            source.DueDate,
            source.PaymentInstructions));
        var toPhone = ChargeMessageComposer.ToInternationalPhone(source.PatientPhone);
        var nowUtc = timeProvider.GetUtcNow().UtcDateTime;

        // Mesmo texto (saldo, vencimento e instruções iguais) há menos de 24 h: não duplica o lembrete nem
        // reenvia ao paciente. Se algo mudou, se o anterior falhou ou foi descartado, um novo é permitido.
        if (await queries.HasRecentReminderAsync(chargeId, body, nowUtc - DuplicateWindow, cancellationToken))
        {
            throw new BusinessRuleException(
                "whatsapp.reminder-duplicated",
                "Já existe um lembrete igual para esta cobrança nas últimas 24 horas. Use o lembrete existente ou descarte-o para gerar outro.");
        }

        var message = new WhatsAppMessage(tenant.OrganizationId, source.PatientId, chargeId, toPhone, gateway.Provider,
            WhatsAppMessageKind.ChargeReminder, body, tenant.UserId, nowUtc);
        messages.Add(message);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        var result = await gateway.SendAsync(new WhatsAppOutgoingMessage(toPhone, body, parameters), cancellationToken);
        switch (result.Status)
        {
            case WhatsAppMessageStatus.Submitted:
                message.MarkSubmitted(result.ProviderMessageId!, timeProvider.GetUtcNow().UtcDateTime);
                break;
            case WhatsAppMessageStatus.Failed:
                message.MarkFailed(result.Error ?? "Falha no envio.");
                break;
            default:
                message.MarkSimulated();
                break;
        }

        auditLogger.Record("whatsapp.charge-reminder", nameof(WhatsAppMessage), message.Id.ToString(),
            new { ChargeId = chargeId, Provider = message.Provider.ToString(), Status = message.Status.ToString() });
        await unitOfWork.SaveChangesAsync(cancellationToken);

        return await queries.GetMessageAsync(message.Id, cancellationToken)
            ?? throw new InvalidOperationException("Mensagem gravada não encontrada.");
    }

    public async Task<WhatsAppMessageDto> DiscardAsync(Guid messageId, CancellationToken cancellationToken)
    {
        EnsureFinanceAccess();
        var message = await messages.FindAsync(messageId, cancellationToken)
            ?? throw new NotFoundException("Lembrete não encontrado.");

        message.Discard();
        auditLogger.Record("whatsapp.reminder-discarded", nameof(WhatsAppMessage), message.Id.ToString(),
            new { message.ChargeId, Provider = message.Provider.ToString() });
        await unitOfWork.SaveChangesAsync(cancellationToken);

        return await queries.GetMessageAsync(message.Id, cancellationToken)
            ?? throw new InvalidOperationException("Mensagem descartada não encontrada.");
    }

    public Task<PagedResult<WhatsAppMessageDto>> ListAsync(WhatsAppMessageQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        EnsureFinanceAccess();
        return queries.ListAsync(query, cancellationToken);
    }

    private TenantInfo EnsureFinanceAccess()
    {
        var tenant = tenantContext.Required;
        return AccessRules.CanManageFinance(tenant)
            ? tenant
            : throw new ForbiddenAccessException("Seu papel não permite enviar ou consultar mensagens de cobrança.");
    }
}

/// <summary>
/// Configurações da organização ativa (nome e instruções de pagamento usadas no lembrete), com o modo do
/// WhatsApp e a política de agenda definidos no servidor (somente leitura).
/// </summary>
public sealed class OrganizationSettingsUseCases(
    IOrganizationSettingsStore organizations,
    IWhatsAppGateway gateway,
    ISchedulingPolicy schedulingPolicy,
    IUnitOfWork unitOfWork,
    ITenantContext tenantContext,
    IAuditLogger auditLogger) : IOrganizationSettingsService
{
    public async Task<OrganizationSettingsDto> GetAsync(CancellationToken cancellationToken)
    {
        var tenant = tenantContext.Required;
        return ToDto(await organizations.GetAsync(tenant.OrganizationId, forUpdate: false, cancellationToken), tenant);
    }

    public async Task<OrganizationSettingsDto> UpdateAsync(UpdateOrganizationSettingsRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var tenant = tenantContext.Required;
        if (!AccessRules.CanManageOrganizationSettings(tenant))
        {
            throw new ForbiddenAccessException("Seu papel não permite alterar as configurações da organização.");
        }

        var organization = await organizations.GetAsync(tenant.OrganizationId, forUpdate: true, cancellationToken);
        organization.UpdateSettings(request.Name, request.PaymentInstructions);
        auditLogger.Record("organization.settings-updated", nameof(Organization), organization.Id.ToString());
        await unitOfWork.SaveChangesAsync(cancellationToken);

        return ToDto(organization, tenant);
    }

    private OrganizationSettingsDto ToDto(Organization organization, TenantInfo tenant) => new(
        organization.Id,
        organization.Name,
        organization.Type,
        organization.PaymentInstructions,
        gateway.Provider,
        schedulingPolicy.AllowOverlappingAppointments,
        AccessRules.CanManageOrganizationSettings(tenant));
}
