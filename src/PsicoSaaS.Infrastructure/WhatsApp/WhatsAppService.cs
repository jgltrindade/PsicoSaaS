using Microsoft.EntityFrameworkCore;
using PsicoSaaS.Application.Abstractions;
using PsicoSaaS.Application.Authorization;
using PsicoSaaS.Application.Common;
using PsicoSaaS.Application.WhatsApp;
using PsicoSaaS.Domain.Entities;
using PsicoSaaS.Domain.Exceptions;
using PsicoSaaS.Infrastructure.Common;
using PsicoSaaS.Infrastructure.Persistence;

namespace PsicoSaaS.Infrastructure.WhatsApp;

/// <summary>
/// Lembretes de cobrança por WhatsApp. O registro é gravado antes do envio (trilha mesmo em falha) e
/// atualizado com o resultado do provedor. Em Demo, nada sai do ambiente: gera-se o link wa.me para
/// o usuário abrir e enviar manualmente.
/// </summary>
public sealed class WhatsAppService(
    AppDbContext db,
    ITenantContext tenantContext,
    IWhatsAppGateway gateway,
    IAuditLogger auditLogger,
    TimeProvider timeProvider) : IWhatsAppService
{
    public WhatsAppProvider ActiveProvider => gateway.Provider;

    public async Task<WhatsAppMessageDto> SendChargeReminderAsync(Guid chargeId, CancellationToken cancellationToken)
    {
        var tenant = EnsureFinanceAccess();

        var data = await (
                from charge in db.Charges
                join appointment in db.Appointments on charge.AppointmentId equals appointment.Id
                join patient in db.Patients on charge.PatientId equals patient.Id
                join organization in db.Organizations on charge.OrganizationId equals organization.Id
                where charge.Id == chargeId
                select new { Charge = charge, appointment.StartsAtUtc, patient.FullName, patient.Phone, organization.Name, organization.PaymentInstructions })
            .AsNoTracking()
            .SingleOrDefaultAsync(cancellationToken)
            ?? throw new NotFoundException("Cobrança não encontrada.");

        if (!data.Charge.IsOpen || data.Charge.Balance <= 0)
        {
            throw new BusinessRuleException("whatsapp.charge-closed", "Só é possível enviar lembrete de cobrança com saldo em aberto.");
        }

        var (body, parameters) = ChargeMessageComposer.Compose(new ChargeMessageData(
            data.FullName,
            data.Name,
            BusinessCalendar.ToLocalDate(data.StartsAtUtc),
            data.Charge.Balance,
            data.Charge.DueDate,
            data.PaymentInstructions));
        var toPhone = ChargeMessageComposer.ToInternationalPhone(data.Phone);

        var now = timeProvider.GetUtcNow().UtcDateTime;
        var message = new WhatsAppMessage(tenant.OrganizationId, data.Charge.PatientId, chargeId, toPhone, gateway.Provider,
            WhatsAppMessageKind.ChargeReminder, body, tenant.UserId, now);
        db.WhatsAppMessages.Add(message);
        await db.SaveChangesAsync(cancellationToken);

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
        await db.SaveChangesAsync(cancellationToken);

        return (await ProjectAsync(db.WhatsAppMessages.Where(m => m.Id == message.Id), cancellationToken)).Single();
    }

    public async Task<PagedResult<WhatsAppMessageDto>> ListAsync(WhatsAppMessageQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        EnsureFinanceAccess();
        var (page, pageSize) = Paging.Normalize(query.Page, query.PageSize);

        var messages = db.WhatsAppMessages.AsQueryable();
        if (query.ChargeId is { } chargeId)
        {
            messages = messages.Where(m => m.ChargeId == chargeId);
        }

        if (query.PatientId is { } patientId)
        {
            messages = messages.Where(m => m.PatientId == patientId);
        }

        var total = await messages.CountAsync(cancellationToken);
        var items = await ProjectAsync(
            messages.OrderByDescending(m => m.CreatedAtUtc).Skip((page - 1) * pageSize).Take(pageSize),
            cancellationToken);

        return new PagedResult<WhatsAppMessageDto>(items, page, pageSize, total);
    }

    private TenantInfo EnsureFinanceAccess()
    {
        var tenant = tenantContext.Required;
        return AccessRules.CanManageFinance(tenant)
            ? tenant
            : throw new ForbiddenAccessException("Seu papel não permite enviar ou consultar mensagens de cobrança.");
    }

    private async Task<List<WhatsAppMessageDto>> ProjectAsync(IQueryable<WhatsAppMessage> messages, CancellationToken cancellationToken)
    {
        var rows = await (
                from message in messages
                join patient in db.Patients on message.PatientId equals patient.Id
                join author in db.Users on message.CreatedByUserId equals author.Id
                select new { Message = message, PatientName = patient.FullName, AuthorName = author.FullName })
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        return rows
            .OrderByDescending(r => r.Message.CreatedAtUtc)
            .Select(r =>
            {
                var m = r.Message;
                return new WhatsAppMessageDto(
                    m.Id,
                    m.PatientId,
                    r.PatientName,
                    m.ChargeId,
                    m.ToPhone,
                    m.Provider,
                    m.Kind,
                    m.Status,
                    m.Body,
                    m.Provider == WhatsAppProvider.Demo ? ChargeMessageComposer.WaMeLink(m.ToPhone, m.Body) : null,
                    m.ProviderMessageId,
                    m.Error,
                    r.AuthorName,
                    m.CreatedAtUtc,
                    m.SentAtUtc);
            })
            .ToList();
    }
}

/// <summary>Configurações da organização ativa (nome e instruções de pagamento).</summary>
public sealed class OrganizationSettingsService(
    AppDbContext db,
    ITenantContext tenantContext,
    IWhatsAppGateway gateway,
    IAuditLogger auditLogger) : IOrganizationSettingsService
{
    public async Task<OrganizationSettingsDto> GetAsync(CancellationToken cancellationToken)
    {
        var tenant = tenantContext.Required;
        var organization = await db.Organizations.AsNoTracking().SingleAsync(o => o.Id == tenant.OrganizationId, cancellationToken);
        return ToDto(organization, tenant);
    }

    public async Task<OrganizationSettingsDto> UpdateAsync(UpdateOrganizationSettingsRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var tenant = tenantContext.Required;
        if (!AccessRules.CanManageOrganizationSettings(tenant))
        {
            throw new ForbiddenAccessException("Seu papel não permite alterar as configurações da organização.");
        }

        var organization = await db.Organizations.SingleAsync(o => o.Id == tenant.OrganizationId, cancellationToken);
        organization.UpdateSettings(request.Name, request.PaymentInstructions);
        auditLogger.Record("organization.settings-updated", nameof(Organization), organization.Id.ToString());
        await db.SaveChangesAsync(cancellationToken);

        return ToDto(organization, tenant);
    }

    private OrganizationSettingsDto ToDto(Organization organization, TenantInfo tenant) => new(
        organization.Id,
        organization.Name,
        organization.Type,
        organization.PaymentInstructions,
        gateway.Provider,
        AccessRules.CanManageOrganizationSettings(tenant));
}
