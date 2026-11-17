using Microsoft.EntityFrameworkCore;
using PsicoSaaS.Application.Common;
using PsicoSaaS.Application.Finance;
using PsicoSaaS.Domain.Entities;
using PsicoSaaS.Infrastructure.Persistence;

namespace PsicoSaaS.Infrastructure.Finance;

/// <summary>
/// Persistência e consultas do financeiro com EF Core. O filtro global de tenant restringe tudo à organização
/// ativa. As consultas projetam direto em DTO (joins com consulta, paciente, profissional e pagamentos).
/// </summary>
public sealed class EfFinanceStore(AppDbContext db) : IChargeRepository, IFinanceQueries
{
    public Task<Charge?> FindAsync(Guid id, CancellationToken cancellationToken) =>
        db.Charges.SingleOrDefaultAsync(c => c.Id == id, cancellationToken);

    public Task<bool> HasActiveChargeAsync(Guid appointmentId, CancellationToken cancellationToken) =>
        db.Charges.AnyAsync(c => c.AppointmentId == appointmentId && c.Status != ChargeStatus.Cancelled, cancellationToken);

    public void Add(Charge charge) => db.Charges.Add(charge);

    public void AddPayment(Payment payment) => db.Payments.Add(payment);

    public Task<AppointmentForBilling?> FindAppointmentAsync(Guid appointmentId, CancellationToken cancellationToken) =>
        db.Appointments
            .AsNoTracking()
            .Where(a => a.Id == appointmentId)
            .Select(a => new AppointmentForBilling(a.Id, a.PatientId, a.StartsAtUtc, a.Status, a.Price))
            .SingleOrDefaultAsync(cancellationToken);

    public async Task<PagedResult<ChargeDto>> ListChargesAsync(ChargeListQuery query, DateOnly today, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var (page, pageSize) = Paging.Normalize(query.Page, query.PageSize);

        var charges = db.Charges.AsQueryable();
        charges = query.Status switch
        {
            null => charges,
            ChargeStatus.Overdue => charges.Where(c => (c.Status == ChargeStatus.Pending || c.Status == ChargeStatus.PartiallyPaid) && c.DueDate < today),
            ChargeStatus.Pending or ChargeStatus.PartiallyPaid => charges.Where(c => c.Status == query.Status && c.DueDate >= today),
            var status => charges.Where(c => c.Status == status),
        };

        if (query.PatientId is { } patientId)
        {
            charges = charges.Where(c => c.PatientId == patientId);
        }

        if (query.AppointmentId is { } appointmentId)
        {
            charges = charges.Where(c => c.AppointmentId == appointmentId);
        }

        if (query.DueFrom is { } dueFrom)
        {
            charges = charges.Where(c => c.DueDate >= dueFrom);
        }

        if (query.DueTo is { } dueTo)
        {
            charges = charges.Where(c => c.DueDate <= dueTo);
        }

        var total = await charges.CountAsync(cancellationToken);
        var ids = await charges
            .OrderByDescending(c => c.DueDate)
            .ThenByDescending(c => c.CreatedAtUtc)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(c => c.Id)
            .ToListAsync(cancellationToken);

        return new PagedResult<ChargeDto>(await ProjectAsync(ids, today, cancellationToken), page, pageSize, total);
    }

    public async Task<ChargeDto?> GetChargeAsync(Guid id, DateOnly today, CancellationToken cancellationToken) =>
        (await ProjectAsync([id], today, cancellationToken)).SingleOrDefault();

    public async Task<FinanceSummaryDto> GetSummaryAsync(DateOnly periodStart, DateOnly periodEnd, DateOnly today, CancellationToken cancellationToken)
    {
        var receivedRows = await (
                from payment in db.Payments
                join charge in db.Charges on payment.ChargeId equals charge.Id
                where payment.PaidOn >= periodStart && payment.PaidOn <= periodEnd && charge.Status != ChargeStatus.Refunded
                group payment by payment.Method into byMethod
                select new { Method = byMethod.Key, Amount = byMethod.Sum(p => p.Amount) })
            .ToListAsync(cancellationToken);

        var billed = await db.Charges
            .Where(c => c.DueDate >= periodStart && c.DueDate <= periodEnd && c.Status != ChargeStatus.Cancelled)
            .SumAsync(c => c.Amount, cancellationToken);

        var open = db.Charges.Where(c => c.Status == ChargeStatus.Pending || c.Status == ChargeStatus.PartiallyPaid);
        var overdue = open.Where(c => c.DueDate < today);

        return new FinanceSummaryDto(
            periodStart,
            periodEnd,
            receivedRows.Sum(r => r.Amount),
            billed,
            await open.SumAsync(c => c.Amount - c.PaidAmount, cancellationToken),
            await overdue.SumAsync(c => c.Amount - c.PaidAmount, cancellationToken),
            await open.CountAsync(cancellationToken),
            await overdue.CountAsync(cancellationToken),
            receivedRows.OrderByDescending(r => r.Amount).Select(r => new PaymentMethodTotalDto(r.Method, r.Amount)).ToList());
    }

    public async Task<IReadOnlyList<Guid>> ChargedAppointmentIdsAsync(IReadOnlyCollection<Guid> appointmentIds, CancellationToken cancellationToken)
    {
        var ids = appointmentIds.ToList();
        return await db.Charges
            .Where(c => ids.Contains(c.AppointmentId) && c.Status != ChargeStatus.Cancelled)
            .Select(c => c.AppointmentId)
            .ToListAsync(cancellationToken);
    }

    private async Task<List<ChargeDto>> ProjectAsync(List<Guid> ids, DateOnly today, CancellationToken cancellationToken)
    {
        if (ids.Count == 0)
        {
            return [];
        }

        var rows = await (
                from charge in db.Charges
                join appointment in db.Appointments on charge.AppointmentId equals appointment.Id
                join patient in db.Patients on charge.PatientId equals patient.Id
                join professional in db.Users on appointment.ProfessionalUserId equals professional.Id
                where ids.Contains(charge.Id)
                select new
                {
                    Charge = charge,
                    appointment.StartsAtUtc,
                    PatientName = patient.FullName,
                    PatientPhone = patient.Phone,
                    ProfessionalName = professional.FullName,
                })
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        var payments = await (
                from payment in db.Payments
                join user in db.Users on payment.RecordedByUserId equals user.Id
                where ids.Contains(payment.ChargeId)
                orderby payment.PaidOn, payment.CreatedAtUtc
                select new { payment.ChargeId, Dto = new PaymentDto(payment.Id, payment.Amount, payment.Method, payment.PaidOn, payment.Notes, user.FullName, payment.CreatedAtUtc) })
            .ToListAsync(cancellationToken);

        var byId = rows.ToDictionary(r => r.Charge.Id);
        return ids.Where(byId.ContainsKey).Select(id =>
        {
            var row = byId[id];
            var c = row.Charge;
            return new ChargeDto(
                c.Id,
                c.AppointmentId,
                row.StartsAtUtc,
                c.PatientId,
                row.PatientName,
                row.PatientPhone,
                row.ProfessionalName,
                c.Amount,
                c.PaidAmount,
                c.Balance,
                c.DueDate,
                c.Description,
                c.EffectiveStatus(today),
                c.StatusReason,
                c.CreatedAtUtc,
                payments.Where(p => p.ChargeId == id).Select(p => p.Dto).ToList());
        }).ToList();
    }
}
