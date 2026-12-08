using PsicoSaaS.Application.Abstractions;
using PsicoSaaS.Application.Appointments;
using PsicoSaaS.Application.Authorization;
using PsicoSaaS.Application.Common;
using PsicoSaaS.Domain.Entities;
using PsicoSaaS.Domain.Enums;
using PsicoSaaS.Domain.Exceptions;

namespace PsicoSaaS.Application.Finance;

/// <summary>
/// Cobranças e pagamentos manuais (fase 2 da ADR-027). Regras: consulta cancelada não gera cobrança; uma cobrança
/// ativa por consulta (verificação + índice único do banco); pagamentos não ultrapassam o saldo (domínio +
/// concorrência otimista); cancelamento só sem pagamentos; com pagamentos, estorno. "Vencida" é derivada da data
/// atual no calendário de São Paulo.
/// </summary>
public sealed class FinanceUseCases(
    IChargeRepository charges,
    IFinanceQueries queries,
    IAppointmentService appointments,
    IUnitOfWork unitOfWork,
    ITenantContext tenantContext,
    IAuditLogger auditLogger,
    TimeProvider timeProvider) : IFinanceService
{
    public const int MaxBillableRangeDays = 180;
    public const int MaxSummaryRangeDays = 366;
    public const int DefaultHistoryMonths = 6;
    public const int MaxHistoryMonths = 12;

    private const string ChargeNotFound = "Cobrança não encontrada.";
    private const string DuplicatedChargeMessage = "Esta consulta já possui uma cobrança. Cancele a cobrança existente para gerar outra.";

    private DateTime UtcNow => timeProvider.GetUtcNow().UtcDateTime;

    private DateOnly Today => BusinessCalendar.Today(timeProvider);

    public Task<PagedResult<ChargeDto>> ListChargesAsync(ChargeListQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        EnsureFinanceAccess();
        return queries.ListChargesAsync(query, Today, cancellationToken);
    }

    public async Task<ChargeDto> GetChargeAsync(Guid id, CancellationToken cancellationToken)
    {
        EnsureFinanceAccess();
        return await queries.GetChargeAsync(id, Today, cancellationToken) ?? throw new NotFoundException(ChargeNotFound);
    }

    public async Task<ChargeDto> CreateChargeAsync(CreateChargeRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var tenant = EnsureFinanceAccess();
        var appointment = await queries.FindAppointmentAsync(request.AppointmentId!.Value, cancellationToken)
            ?? throw new BusinessRuleException("charge.appointment-invalid", "Consulta não encontrada nesta organização.");

        if (appointment.Status == AppointmentStatus.Cancelled)
        {
            throw new BusinessRuleException("charge.appointment-cancelled", "Consulta cancelada não gera cobrança.");
        }

        if (await charges.HasActiveChargeAsync(appointment.Id, cancellationToken))
        {
            throw new BusinessRuleException("charge.duplicated", DuplicatedChargeMessage);
        }

        var appointmentDate = BusinessCalendar.ToLocalDate(appointment.StartsAtUtc);
        var charge = new Charge(
            tenant.OrganizationId,
            appointment.Id,
            appointment.PatientId,
            request.Amount ?? appointment.Price,
            request.DueDate ?? appointmentDate,
            string.IsNullOrWhiteSpace(request.Description) ? Charge.DefaultDescription(appointmentDate) : request.Description,
            tenant.UserId,
            UtcNow);

        charges.Add(charge);
        auditLogger.Record("charge.created", nameof(Charge), charge.Id.ToString(), new { charge.Amount, charge.AppointmentId });
        try
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }
        catch (UniqueConstraintViolationException ex) when (ex.ConstraintName == UniqueConstraints.ActiveChargePerAppointment)
        {
            // Duas requisições simultâneas passaram pela verificação acima: o índice único do banco decide.
            throw new BusinessRuleException("charge.duplicated", DuplicatedChargeMessage);
        }

        return await GetChargeAsync(charge.Id, cancellationToken);
    }

    public async Task<ChargeDto> RegisterPaymentAsync(Guid chargeId, RegisterPaymentRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var tenant = EnsureFinanceAccess();
        var today = Today;
        var paidOn = request.PaidOn ?? today;
        if (paidOn > today)
        {
            throw new BusinessRuleException("payment.future", "A data do pagamento não pode ser futura.");
        }

        var charge = await LoadChargeAsync(chargeId, cancellationToken);
        var payment = charge.RegisterPayment(request.Amount!.Value, request.Method!.Value, paidOn, request.Notes, tenant.UserId, UtcNow);

        charges.AddPayment(payment);
        auditLogger.Record("charge.payment-registered", nameof(Charge), charge.Id.ToString(),
            new { payment.Amount, Method = payment.Method.ToString(), Status = charge.Status.ToString() });

        // Pagamento simultâneo gravado entre a leitura e esta escrita → ConcurrencyConflictException (409).
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return await GetChargeAsync(charge.Id, cancellationToken);
    }

    public async Task<ChargeDto> CancelChargeAsync(Guid chargeId, string reason, CancellationToken cancellationToken)
    {
        EnsureFinanceAccess();
        var charge = await LoadChargeAsync(chargeId, cancellationToken);
        charge.Cancel(reason, UtcNow);

        auditLogger.Record("charge.cancelled", nameof(Charge), charge.Id.ToString());
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return await GetChargeAsync(charge.Id, cancellationToken);
    }

    public async Task<ChargeDto> RefundChargeAsync(Guid chargeId, string reason, CancellationToken cancellationToken)
    {
        EnsureFinanceAccess();
        var charge = await LoadChargeAsync(chargeId, cancellationToken);
        charge.Refund(reason, UtcNow);

        auditLogger.Record("charge.refunded", nameof(Charge), charge.Id.ToString(), new { charge.PaidAmount });
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return await GetChargeAsync(charge.Id, cancellationToken);
    }

    public Task<FinanceSummaryDto> GetSummaryAsync(DateOnly? startDate, DateOnly? endDate, CancellationToken cancellationToken)
    {
        EnsureFinanceAccess();
        var today = Today;
        var start = startDate ?? new DateOnly(today.Year, today.Month, 1);
        var end = endDate ?? start.AddMonths(1).AddDays(-1);
        if (end < start || end.DayNumber - start.DayNumber > MaxSummaryRangeDays)
        {
            throw new BusinessRuleException("finance.range", "Informe um período válido de até um ano.");
        }

        return queries.GetSummaryAsync(start, end, today, cancellationToken);
    }

    public Task<IReadOnlyList<MonthlyTotalsDto>> GetMonthlyTotalsAsync(DateOnly? until, int? months, CancellationToken cancellationToken)
    {
        EnsureFinanceAccess();
        var count = months ?? DefaultHistoryMonths;
        if (count is < 1 or > MaxHistoryMonths)
        {
            throw new BusinessRuleException("finance.history-range", $"Informe de 1 a {MaxHistoryMonths} meses.");
        }

        var last = until ?? Today;
        var firstMonth = new DateOnly(last.Year, last.Month, 1).AddMonths(1 - count);
        return queries.GetMonthlyTotalsAsync(firstMonth, count, cancellationToken);
    }

    public Task<PagedResult<PaymentListItemDto>> ListPaymentsAsync(PaymentListQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        EnsureFinanceAccess();
        var today = Today;
        var from = query.From ?? new DateOnly(today.Year, today.Month, 1);
        var to = query.To ?? from.AddMonths(1).AddDays(-1);
        if (to < from || to.DayNumber - from.DayNumber > MaxSummaryRangeDays)
        {
            throw new BusinessRuleException("finance.range", "Informe um período válido de até um ano.");
        }

        return queries.ListPaymentsAsync(query, from, to, today, cancellationToken);
    }

    public async Task<IReadOnlyList<AppointmentDto>> ListBillableAppointmentsAsync(DateOnly startDate, DateOnly endDate, CancellationToken cancellationToken)
    {
        EnsureFinanceAccess();
        if (endDate < startDate || endDate.DayNumber - startDate.DayNumber > MaxBillableRangeDays)
        {
            throw new BusinessRuleException("finance.billable-range", $"Informe um período válido de até {MaxBillableRangeDays} dias.");
        }

        // A consulta da agenda aceita até 62 dias por chamada: o período é dividido em janelas.
        var found = new List<AppointmentDto>();
        for (var windowStart = startDate; windowStart <= endDate; windowStart = windowStart.AddDays(AppointmentRangeQuery.MaxRangeDays))
        {
            var windowEnd = DateOnly.FromDayNumber(Math.Min(windowStart.AddDays(AppointmentRangeQuery.MaxRangeDays - 1).DayNumber, endDate.DayNumber));
            found.AddRange(await appointments.ListAsync(new AppointmentRangeQuery
            {
                From = BusinessCalendar.StartOfDay(windowStart),
                To = BusinessCalendar.StartOfDay(windowEnd.AddDays(1)),
            }, cancellationToken));
        }

        var distinct = found.DistinctBy(a => a.Id).ToList();
        var charged = (await queries.ChargedAppointmentIdsAsync(distinct.Select(a => a.Id).ToList(), cancellationToken)).ToHashSet();

        return distinct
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
        await charges.FindAsync(id, cancellationToken) ?? throw new NotFoundException(ChargeNotFound);
}
