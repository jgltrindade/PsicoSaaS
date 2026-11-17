using Microsoft.EntityFrameworkCore;
using PsicoSaaS.Application.Common;
using PsicoSaaS.Application.WhatsApp;
using PsicoSaaS.Domain.Entities;
using PsicoSaaS.Domain.Enums;
using PsicoSaaS.Infrastructure.Persistence;

namespace PsicoSaaS.Infrastructure.WhatsApp;

/// <summary>Persistência e consultas de mensagens de WhatsApp e das configurações da organização (EF Core).</summary>
public sealed class EfWhatsAppStore(AppDbContext db) : IWhatsAppMessageRepository, IWhatsAppQueries, IOrganizationSettingsStore
{
    public void Add(WhatsAppMessage message) => db.WhatsAppMessages.Add(message);

    public Task<WhatsAppMessage?> FindAsync(Guid messageId, CancellationToken cancellationToken) =>
        db.WhatsAppMessages.SingleOrDefaultAsync(m => m.Id == messageId, cancellationToken);

    public Task<bool> HasRecentReminderAsync(Guid chargeId, string body, DateTime sinceUtc, CancellationToken cancellationToken) =>
        db.WhatsAppMessages.AnyAsync(
            m => m.ChargeId == chargeId
                && m.Kind == WhatsAppMessageKind.ChargeReminder
                && (m.Status == WhatsAppMessageStatus.Simulated || m.Status == WhatsAppMessageStatus.Submitted)
                && m.CreatedAtUtc >= sinceUtc
                && m.Body == body,
            cancellationToken);

    public Task<ChargeReminderSource?> GetReminderSourceAsync(Guid chargeId, CancellationToken cancellationToken) =>
        (from charge in db.Charges
         join appointment in db.Appointments on charge.AppointmentId equals appointment.Id
         join patient in db.Patients on charge.PatientId equals patient.Id
         join organization in db.Organizations on charge.OrganizationId equals organization.Id
         where charge.Id == chargeId
         select new ChargeReminderSource(
             charge.Id,
             charge.PatientId,
             charge.Status == ChargeStatus.Pending || charge.Status == ChargeStatus.PartiallyPaid,
             charge.Status == ChargeStatus.Cancelled || charge.Status == ChargeStatus.Refunded ? 0 : charge.Amount - charge.PaidAmount,
             charge.DueDate,
             appointment.StartsAtUtc,
             appointment.Status,
             patient.FullName,
             patient.Phone,
             organization.Name,
             organization.PaymentInstructions))
        .AsNoTracking()
        .SingleOrDefaultAsync(cancellationToken);

    public async Task<WhatsAppMessageDto?> GetMessageAsync(Guid messageId, CancellationToken cancellationToken) =>
        (await ProjectAsync(db.WhatsAppMessages.Where(m => m.Id == messageId), cancellationToken)).SingleOrDefault();

    public async Task<PagedResult<WhatsAppMessageDto>> ListAsync(WhatsAppMessageQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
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

        if (!query.IncludeDiscarded)
        {
            messages = messages.Where(m => m.Status != WhatsAppMessageStatus.Discarded);
        }

        var total = await messages.CountAsync(cancellationToken);
        var items = await ProjectAsync(
            messages.OrderByDescending(m => m.CreatedAtUtc).Skip((page - 1) * pageSize).Take(pageSize),
            cancellationToken);

        return new PagedResult<WhatsAppMessageDto>(items, page, pageSize, total);
    }

    public async Task<Organization> GetAsync(Guid organizationId, bool forUpdate, CancellationToken cancellationToken)
    {
        var organizations = forUpdate ? db.Organizations : db.Organizations.AsNoTracking();
        return await organizations.SingleAsync(o => o.Id == organizationId, cancellationToken);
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
                    // Link de envio manual só para lembrete Demo ativo (descartado não deve ser enviado).
                    m.Provider == WhatsAppProvider.Demo && m.Status != WhatsAppMessageStatus.Discarded
                        ? ChargeMessageComposer.WaMeLink(m.ToPhone, m.Body)
                        : null,
                    m.ProviderMessageId,
                    m.Error,
                    r.AuthorName,
                    m.CreatedAtUtc,
                    m.SentAtUtc);
            })
            .ToList();
    }
}
