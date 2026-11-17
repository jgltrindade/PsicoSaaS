using System.Globalization;
using Microsoft.EntityFrameworkCore;
using PsicoSaaS.Application.Abstractions;
using PsicoSaaS.Application.Appointments;
using PsicoSaaS.Application.Authorization;
using PsicoSaaS.Application.Common;
using PsicoSaaS.Application.Finance;
using PsicoSaaS.Domain.Entities;
using PsicoSaaS.Domain.Enums;
using PsicoSaaS.Domain.Exceptions;
using PsicoSaaS.Infrastructure.Common;
using PsicoSaaS.Infrastructure.Persistence;

namespace PsicoSaaS.Infrastructure.Finance;

/// <summary>
/// Cobranças e pagamentos manuais. Regras: consulta cancelada não gera cobrança; uma cobrança ativa
/// por consulta; pagamentos não ultrapassam o saldo (validação de domínio + concorrência otimista);
/// cancelamento só sem pagamentos; com pagamentos, estorno. "Vencida" é derivada da data atual (Brasília).
/// </summary>
public sealed class FinanceService(
    AppDbContext db,
    ITenantContext tenantContext,
    IAppointmentService appointmentService,
    IAuditLogger auditLogger,
    TimeProvider timeProvider) : IFinanceService
{
    private const string ChargeNotFound = "Cobrança não encontrada.";
    private const int MaxBillableRangeDays = 180;

    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    private DateTime UtcNow => timeProvider.GetUtcNow().UtcDateTime;

    private DateOnly Today => BusinessCalendar.Today(timeProvider);

    public async Task<PagedResult<ChargeDto>> ListChargesAsync(ChargeListQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        EnsureFinanceAccess();
        var (page, pageSize) = Paging.Normalize(query.Page, query.PageSize);
        var today = Today;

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

        return new PagedResult<ChargeDto>(await ProjectAsync(ids, cancellationToken), page, pageSize, total);
    }

    public async Task<ChargeDto> GetChargeAsync(Guid id, CancellationToken cancellationToken)
    {
        EnsureFinanceAccess();
        return (await ProjectAsync([id], cancellationToken)).SingleOrDefault()
            ?? throw new NotFoundException(ChargeNotFound);
    }

    public async Task<ChargeDto> CreateChargeAsync(CreateChargeRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var tenant = EnsureFinanceAccess();
        var appointmentId = request.AppointmentId!.Value;

        var appointment = await db.Appointments.AsNoTracking().SingleOrDefaultAsync(a => a.Id == appointmentId, cancellationToken)
            ?? throw new BusinessRuleException("charge.appointment-invalid", "Consulta não encontrada nesta organização.");

        if (appointment.Status == AppointmentStatus.Cancelled)
        {
            throw new BusinessRuleException("charge.appointment-cancelled", "Consulta cancelada não gera cobrança.");
        }

        if (await db.Charges.AnyAsync(c => c.AppointmentId == appointmentId && c.Status != ChargeStatus.Cancelled, cancellationToken))
        {
            throw new BusinessRuleException("charge.duplicated", "Esta consulta já possui uma cobrança. Cancele a cobrança existente para gerar outra.");
        }

        var appointmentDate = BusinessCalendar.ToLocalDate(appointment.StartsAtUtc);
        var description = string.IsNullOrWhiteSpace(request.Description)
            ? $"Consulta de {appointmentDate.ToString("dd/MM/yyyy", PtBr)}"
            : request.Description;

        var charge = new Charge(
            tenant.OrganizationId,
            appointment.Id,
            appointment.PatientId,
            request.Amount ?? appointment.Price,
            request.DueDate ?? appointmentDate,
            description,
            tenant.UserId,
            UtcNow);

        db.Charges.Add(charge);
        auditLogger.Record("charge.created", nameof(Charge), charge.Id.ToString(), new { charge.Amount, charge.AppointmentId });
        await db.SaveChangesAsync(cancellationToken);

        return await GetChargeAsync(charge.Id, cancellationToken);
    }

    public async Task<ChargeDto> RegisterPaymentAsync(Guid chargeId, RegisterPaymentRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var tenant = EnsureFinanceAccess();
        var paidOn = request.PaidOn ?? Today;
        if (paidOn > Today)
        {
            throw new BusinessRuleException("payment.future", "A data do pagamento não pode ser futura.");
        }

        var charge = await LoadChargeAsync(chargeId, cancellationToken);
        var payment = charge.RegisterPayment(request.Amount!.Value, request.Method!.Value, paidOn, request.Notes, tenant.UserId, UtcNow);

        db.Payments.Add(payment);
        auditLogger.Record("charge.payment-registered", nameof(Charge), charge.Id.ToString(),
            new { payment.Amount, Method = payment.Method.ToString(), Status = charge.Status.ToString() });

        // PaidAmount/Status são tokens de concorrência: se outro pagamento foi gravado entre a
        // leitura e esta escrita, o EF lança DbUpdateConcurrencyException (resposta 409).
        await db.SaveChangesAsync(cancellationToken);
        return await GetChargeAsync(charge.Id, cancellationToken);
    }

    public async Task<ChargeDto> CancelChargeAsync(Guid chargeId, string reason, CancellationToken cancellationToken)
    {
        EnsureFinanceAccess();
        var charge = await LoadChargeAsync(chargeId, cancellationToken);
        charge.Cancel(reason, UtcNow);

        auditLogger.Record("charge.cancelled", nameof(Charge), charge.Id.ToString());
        await db.SaveChangesAsync(cancellationToken);
        return await GetChargeAsync(charge.Id, cancellationToken);
    }

    public async Task<ChargeDto> RefundChargeAsync(Guid chargeId, string reason, CancellationToken cancellationToken)
    {
        EnsureFinanceAccess();
        var charge = await LoadChargeAsync(chargeId, cancellationToken);
        charge.Refund(reason, UtcNow);

        auditLogger.Record("charge.refunded", nameof(Charge), charge.Id.ToString(), new { charge.PaidAmount });
        await db.SaveChangesAsync(cancellationToken);
        return await GetChargeAsync(charge.Id, cancellationToken);
    }

    public async Task<FinanceSummaryDto> GetSummaryAsync(DateOnly? startDate, DateOnly? endDate, CancellationToken cancellationToken)
    {
        EnsureFinanceAccess();
        var today = Today;
        var start = startDate ?? new DateOnly(today.Year, today.Month, 1);
        var end = endDate ?? start.AddMonths(1).AddDays(-1);
        if (end < start || end.DayNumber - start.DayNumber > 366)
        {
            throw new BusinessRuleException("finance.range", "Informe um período válido de até um ano.");
        }

        var receivedRows = await (
                from payment in db.Payments
                join charge in db.Charges on payment.ChargeId equals charge.Id
                where payment.PaidOn >= start && payment.PaidOn <= end && charge.Status != ChargeStatus.Refunded
                group payment by payment.Method into byMethod
                select new { Method = byMethod.Key, Amount = byMethod.Sum(p => p.Amount) })
            .ToListAsync(cancellationToken);

        var billed = await db.Charges
            .Where(c => c.DueDate >= start && c.DueDate <= end && c.Status != ChargeStatus.Cancelled)
            .SumAsync(c => c.Amount, cancellationToken);

        var open = db.Charges.Where(c => c.Status == ChargeStatus.Pending || c.Status == ChargeStatus.PartiallyPaid);
        var overdue = open.Where(c => c.DueDate < today);

        return new FinanceSummaryDto(
            start,
            end,
            receivedRows.Sum(r => r.Amount),
            billed,
            await open.SumAsync(c => c.Amount - c.PaidAmount, cancellationToken),
            await overdue.SumAsync(c => c.Amount - c.PaidAmount, cancellationToken),
            await open.CountAsync(cancellationToken),
            await overdue.CountAsync(cancellationToken),
            receivedRows.OrderByDescending(r => r.Amount).Select(r => new PaymentMethodTotalDto(r.Method, r.Amount)).ToList());
    }

    public async Task<IReadOnlyList<AppointmentDto>> ListBillableAppointmentsAsync(DateOnly startDate, DateOnly endDate, CancellationToken cancellationToken)
    {
        EnsureFinanceAccess();
        if (endDate < startDate || endDate.DayNumber - startDate.DayNumber > MaxBillableRangeDays)
        {
            throw new BusinessRuleException("finance.billable-range", $"Informe um período válido de até {MaxBillableRangeDays} dias.");
        }

        // A consulta da agenda aceita até 62 dias por chamada: o período é dividido em janelas.
        var appointments = new List<AppointmentDto>();
        for (var windowStart = startDate; windowStart <= endDate; windowStart = windowStart.AddDays(AppointmentRangeQuery.MaxRangeDays))
        {
            var windowEnd = DateOnly.FromDayNumber(Math.Min(windowStart.AddDays(AppointmentRangeQuery.MaxRangeDays - 1).DayNumber, endDate.DayNumber));
            appointments.AddRange(await appointmentService.ListAsync(new AppointmentRangeQuery
            {
                From = StartOfDay(windowStart),
                To = StartOfDay(windowEnd.AddDays(1)),
            }, cancellationToken));
        }

        appointments = appointments.DistinctBy(a => a.Id).ToList();
        var ids = appointments.Select(a => a.Id).ToList();
        var charged = await db.Charges
            .Where(c => ids.Contains(c.AppointmentId) && c.Status != ChargeStatus.Cancelled)
            .Select(c => c.AppointmentId)
            .ToListAsync(cancellationToken);

        return appointments
            .Where(a => a.Status != AppointmentStatus.Cancelled && !charged.Contains(a.Id))
            .OrderByDescending(a => a.StartsAtUtc)
            .ToList();
    }

    private TenantInfo EnsureFinanceAccess()
    {
        var tenant = tenantContext.Required;
        return AccessRules.CanManageFinance(tenant)
            ? tenant
            : throw new ForbiddenAccessException("Seu papel não permite acessar o financeiro.");
    }

    private async Task<Charge> LoadChargeAsync(Guid id, CancellationToken cancellationToken) =>
        await db.Charges.SingleOrDefaultAsync(c => c.Id == id, cancellationToken)
        ?? throw new NotFoundException(ChargeNotFound);

    private static DateTimeOffset StartOfDay(DateOnly date)
    {
        var local = date.ToDateTime(TimeOnly.MinValue);
        return new DateTimeOffset(local, BusinessCalendar.SaoPaulo.GetUtcOffset(local));
    }

    private async Task<List<ChargeDto>> ProjectAsync(List<Guid> ids, CancellationToken cancellationToken)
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

        var today = Today;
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
