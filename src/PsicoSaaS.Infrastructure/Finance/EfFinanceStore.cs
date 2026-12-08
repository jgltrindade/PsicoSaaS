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

        if (query.Open == true)
        {
            charges = charges.Where(c => c.Status == ChargeStatus.Pending || c.Status == ChargeStatus.PartiallyPaid);
        }

        if (query.ProfessionalUserId is { } professionalUserId)
        {
            charges = charges.Where(c => db.Appointments.Any(a => a.Id == c.AppointmentId && a.ProfessionalUserId == professionalUserId));
        }

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var term = query.Search.Trim();
            charges = charges.Where(c => db.Patients.Any(p => p.Id == c.PatientId && p.FullName.Contains(term)));
        }

        var total = await charges.CountAsync(cancellationToken);
        var ordered = query.Sort == ChargeSort.DueDateAsc
            ? charges.OrderBy(c => c.DueDate).ThenBy(c => c.CreatedAtUtc)
            : charges.OrderByDescending(c => c.DueDate).ThenByDescending(c => c.CreatedAtUtc);
        var ids = await ordered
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

        // Só as cobranças com saldo: poucas por organização, então as faixas são calculadas em memória.
        var open = await db.Charges
            .Where(c => c.Status == ChargeStatus.Pending || c.Status == ChargeStatus.PartiallyPaid)
            .Select(c => new OpenChargeRow(c.PatientId, c.DueDate, c.Amount - c.PaidAmount))
            .ToListAsync(cancellationToken);
        var overdue = open.Where(c => c.DueDate < today).ToList();

        return new FinanceSummaryDto(
            periodStart,
            periodEnd,
            receivedRows.Sum(r => r.Amount),
            billed,
            open.Sum(c => c.Balance),
            overdue.Sum(c => c.Balance),
            open.Count,
            overdue.Count,
            receivedRows.OrderByDescending(r => r.Amount).Select(r => new PaymentMethodTotalDto(r.Method, r.Amount)).ToList(),
            open.Select(c => c.PatientId).Distinct().Count(),
            new OpenBalanceAgingDto(
                Bucket(open, today, int.MinValue, 0),
                Bucket(open, today, 1, 7),
                Bucket(open, today, 8, 30),
                Bucket(open, today, 31, int.MaxValue)));
    }

    public async Task<IReadOnlyList<MonthlyTotalsDto>> GetMonthlyTotalsAsync(DateOnly firstMonth, int months, CancellationToken cancellationToken)
    {
        var lastDay = firstMonth.AddMonths(months).AddDays(-1);
        var received = await (
                from payment in db.Payments
                join charge in db.Charges on payment.ChargeId equals charge.Id
                where payment.PaidOn >= firstMonth && payment.PaidOn <= lastDay && charge.Status != ChargeStatus.Refunded
                group payment by payment.PaidOn into byDay
                select new { Day = byDay.Key, Amount = byDay.Sum(p => p.Amount) })
            .ToListAsync(cancellationToken);
        var billed = await db.Charges
            .Where(c => c.DueDate >= firstMonth && c.DueDate <= lastDay && c.Status != ChargeStatus.Cancelled)
            .GroupBy(c => c.DueDate)
            .Select(byDay => new { Day = byDay.Key, Amount = byDay.Sum(c => c.Amount) })
            .ToListAsync(cancellationToken);

        return Enumerable.Range(0, months).Select(index =>
        {
            var month = firstMonth.AddMonths(index);
            var next = month.AddMonths(1);
            return new MonthlyTotalsDto(
                month,
                received.Where(r => r.Day >= month && r.Day < next).Sum(r => r.Amount),
                billed.Where(b => b.Day >= month && b.Day < next).Sum(b => b.Amount));
        }).ToList();
    }

    public async Task<PagedResult<PaymentListItemDto>> ListPaymentsAsync(PaymentListQuery query, DateOnly periodStart, DateOnly periodEnd, DateOnly today, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var (page, pageSize) = Paging.Normalize(query.Page, query.PageSize);

        var rows =
            from payment in db.Payments
            join charge in db.Charges on payment.ChargeId equals charge.Id
            join appointment in db.Appointments on charge.AppointmentId equals appointment.Id
            join patient in db.Patients on charge.PatientId equals patient.Id
            join professional in db.Users on appointment.ProfessionalUserId equals professional.Id
            where payment.PaidOn >= periodStart && payment.PaidOn <= periodEnd && charge.Status != ChargeStatus.Refunded
            select new
            {
                Payment = payment,
                Charge = charge,
                appointment.ProfessionalUserId,
                PatientName = patient.FullName,
                ProfessionalName = professional.FullName,
            };

        if (query.ProfessionalUserId is { } professionalUserId)
        {
            rows = rows.Where(r => r.ProfessionalUserId == professionalUserId);
        }

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var term = query.Search.Trim();
            rows = rows.Where(r => r.PatientName.Contains(term));
        }

        var total = await rows.CountAsync(cancellationToken);
        var items = await rows
            .OrderByDescending(r => r.Payment.PaidOn)
            .ThenByDescending(r => r.Payment.CreatedAtUtc)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        return new PagedResult<PaymentListItemDto>(
            items.Select(r => new PaymentListItemDto(
                r.Payment.Id,
                r.Charge.Id,
                r.Charge.PatientId,
                r.PatientName,
                r.ProfessionalName,
                r.Payment.Amount,
                r.Payment.Method,
                r.Payment.PaidOn,
                r.Charge.EffectiveStatus(today),
                r.Charge.Balance)).ToList(),
            page,
            pageSize,
            total);
    }

    private static AgingBucketDto Bucket(List<OpenChargeRow> open, DateOnly today, int minLateDays, int maxLateDays)
    {
        var inBucket = open.Where(c =>
        {
            var lateDays = today.DayNumber - c.DueDate.DayNumber;
            return lateDays >= minLateDays && lateDays <= maxLateDays;
        }).ToList();
        return new AgingBucketDto(inBucket.Sum(c => c.Balance), inBucket.Count);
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

    private sealed record OpenChargeRow(Guid PatientId, DateOnly DueDate, decimal Balance);
}
