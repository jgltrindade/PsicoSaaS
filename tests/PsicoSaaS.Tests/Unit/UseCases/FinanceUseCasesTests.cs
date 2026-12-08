using PsicoSaaS.Application.Abstractions;
using PsicoSaaS.Application.Appointments;
using PsicoSaaS.Application.Common;
using PsicoSaaS.Application.Finance;
using PsicoSaaS.Domain.Entities;
using PsicoSaaS.Domain.Enums;
using PsicoSaaS.Domain.Exceptions;

namespace PsicoSaaS.Tests.Unit.UseCases;

/// <summary>Fase 2 da ADR-027: regras do financeiro testadas sem MySQL.</summary>
public sealed class FinanceUseCasesTests
{
    // 17/11/2026 15:00 UTC = 12:00 em São Paulo.
    private static readonly DateTimeOffset Now = new(2026, 11, 17, 15, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly Today = new(2026, 11, 17);
    private static readonly Guid OrganizationId = Guid.NewGuid();

    private readonly FakeFinance _finance = new();
    private readonly FakeAppointments _appointments = new();
    private readonly FakeUnitOfWork _unitOfWork = new();
    private readonly FakeAudit _audit = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private FinanceUseCases UseCases(params OrganizationRole[] roles) =>
        new(_finance, _finance, _appointments, _unitOfWork, new FakeTenant(OrganizationId, Guid.NewGuid(), roles), _audit, new FixedClock(Now));

    private FinanceUseCases AsFinancial() => UseCases(OrganizationRole.Financial);

    private AppointmentForBilling Appointment(AppointmentStatus status = AppointmentStatus.Completed, decimal price = 250m)
    {
        // 16/11 às 23:30 em São Paulo = 17/11 02:30 UTC: o vencimento padrão segue a data local (16/11).
        var appointment = new AppointmentForBilling(Guid.NewGuid(), Guid.NewGuid(), new DateTime(2026, 11, 17, 2, 30, 0, DateTimeKind.Utc), status, price);
        _finance.Appointments.Add(appointment);
        return appointment;
    }

    [Theory]
    [InlineData(OrganizationRole.Receptionist)]
    [InlineData(OrganizationRole.Psychologist)]
    public async Task Roles_without_finance_access_are_refused_everywhere(OrganizationRole role)
    {
        var useCases = UseCases(role);
        await Assert.ThrowsAsync<ForbiddenAccessException>(() => useCases.ListChargesAsync(new ChargeListQuery(), Ct));
        await Assert.ThrowsAsync<ForbiddenAccessException>(() => useCases.CreateChargeAsync(new CreateChargeRequest { AppointmentId = Guid.NewGuid() }, Ct));
        await Assert.ThrowsAsync<ForbiddenAccessException>(() => useCases.GetSummaryAsync(null, null, Ct));
        await Assert.ThrowsAsync<ForbiddenAccessException>(() => useCases.ListBillableAppointmentsAsync(Today, Today, Ct));
        await Assert.ThrowsAsync<ForbiddenAccessException>(() => useCases.GetMonthlyTotalsAsync(null, null, Ct));
        await Assert.ThrowsAsync<ForbiddenAccessException>(() => useCases.ListPaymentsAsync(new PaymentListQuery(), Ct));
        Assert.Equal(0, _unitOfWork.Saves);
    }

    [Fact]
    public async Task Charge_defaults_come_from_the_appointment_in_sao_paulo_calendar()
    {
        var appointment = Appointment(price: 230m);

        var charge = await AsFinancial().CreateChargeAsync(new CreateChargeRequest { AppointmentId = appointment.Id }, Ct);

        Assert.Equal(230m, charge.Amount);
        Assert.Equal(new DateOnly(2026, 11, 16), charge.DueDate);
        Assert.Equal("Consulta de 16/11/2026", charge.Description);
        Assert.Equal(ChargeStatus.Overdue, charge.Status); // venceu ontem, em aberto
        Assert.Equal(["charge.created"], _audit.Actions);
        Assert.Equal(1, _unitOfWork.Saves);
    }

    [Fact]
    public async Task Charge_is_refused_for_unknown_cancelled_or_already_charged_appointments()
    {
        var useCases = AsFinancial();
        await AssertCodeAsync("charge.appointment-invalid", () => useCases.CreateChargeAsync(new CreateChargeRequest { AppointmentId = Guid.NewGuid() }, Ct));

        var cancelled = Appointment(AppointmentStatus.Cancelled);
        await AssertCodeAsync("charge.appointment-cancelled", () => useCases.CreateChargeAsync(new CreateChargeRequest { AppointmentId = cancelled.Id }, Ct));

        var charged = Appointment();
        await useCases.CreateChargeAsync(new CreateChargeRequest { AppointmentId = charged.Id }, Ct);
        await AssertCodeAsync("charge.duplicated", () => useCases.CreateChargeAsync(new CreateChargeRequest { AppointmentId = charged.Id }, Ct));
    }

    [Fact]
    public async Task Concurrent_duplicate_detected_by_the_database_becomes_the_same_business_error()
    {
        var appointment = Appointment();
        _unitOfWork.FailWith = new UniqueConstraintViolationException(UniqueConstraints.ActiveChargePerAppointment);

        await AssertCodeAsync("charge.duplicated", () => AsFinancial().CreateChargeAsync(new CreateChargeRequest { AppointmentId = appointment.Id }, Ct));

        // Outra restrição não é mascarada (consulta nova: o fake guardou a cobrança da tentativa anterior).
        _unitOfWork.FailWith = new UniqueConstraintViolationException("OUTRO_INDICE");
        var other = Appointment();
        await Assert.ThrowsAsync<UniqueConstraintViolationException>(() => AsFinancial().CreateChargeAsync(new CreateChargeRequest { AppointmentId = other.Id }, Ct));
    }

    [Fact]
    public async Task Payments_follow_domain_rules_and_cannot_be_in_the_future()
    {
        var useCases = AsFinancial();
        var charge = await useCases.CreateChargeAsync(new CreateChargeRequest { AppointmentId = Appointment().Id, DueDate = Today.AddDays(5) }, Ct);

        await AssertCodeAsync("payment.future", () => useCases.RegisterPaymentAsync(charge.Id,
            new RegisterPaymentRequest { Amount = 10m, Method = PaymentMethod.Pix, PaidOn = Today.AddDays(1) }, Ct));

        var partial = await useCases.RegisterPaymentAsync(charge.Id, new RegisterPaymentRequest { Amount = 100m, Method = PaymentMethod.Pix }, Ct);
        Assert.Equal((ChargeStatus.PartiallyPaid, 150m), (partial.Status, partial.Balance));

        await AssertCodeAsync("payment.exceeds-balance", () => useCases.RegisterPaymentAsync(charge.Id,
            new RegisterPaymentRequest { Amount = 200m, Method = PaymentMethod.Cash }, Ct));

        var paid = await useCases.RegisterPaymentAsync(charge.Id, new RegisterPaymentRequest { Amount = 150m, Method = PaymentMethod.Cash }, Ct);
        Assert.Equal((ChargeStatus.Paid, 0m), (paid.Status, paid.Balance));
        Assert.Equal(2, _finance.Payments.Count);
        Assert.Equal(2, _audit.Actions.Count(a => a == "charge.payment-registered"));

        await AssertCodeAsync("charge.cancel", () => useCases.CancelChargeAsync(charge.Id, "Erro", Ct));
        Assert.Equal(ChargeStatus.Refunded, (await useCases.RefundChargeAsync(charge.Id, "Devolução", Ct)).Status);
        await Assert.ThrowsAsync<NotFoundException>(() => useCases.CancelChargeAsync(Guid.NewGuid(), "x", Ct));
    }

    [Fact]
    public async Task Concurrency_conflict_on_payment_is_not_swallowed()
    {
        var useCases = AsFinancial();
        var charge = await useCases.CreateChargeAsync(new CreateChargeRequest { AppointmentId = Appointment().Id }, Ct);
        _unitOfWork.FailWith = new ConcurrencyConflictException();

        await Assert.ThrowsAsync<ConcurrencyConflictException>(() =>
            useCases.RegisterPaymentAsync(charge.Id, new RegisterPaymentRequest { Amount = 10m, Method = PaymentMethod.Pix }, Ct));
    }

    [Fact]
    public async Task Summary_defaults_to_current_month_and_limits_the_range()
    {
        await AsFinancial().GetSummaryAsync(null, null, Ct);
        Assert.Equal((new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 30), Today), _finance.LastSummaryRequest);

        await AssertCodeAsync("finance.range", () => AsFinancial().GetSummaryAsync(Today, Today.AddDays(-1), Ct));
        await AssertCodeAsync("finance.range", () => AsFinancial().GetSummaryAsync(Today, Today.AddDays(367), Ct));
    }

    [Fact]
    public async Task Monthly_history_ends_in_the_requested_month_and_limits_the_count()
    {
        await AsFinancial().GetMonthlyTotalsAsync(null, null, Ct);
        Assert.Equal((new DateOnly(2026, 6, 1), 6), _finance.LastMonthlyRequest);

        await AsFinancial().GetMonthlyTotalsAsync(new DateOnly(2026, 3, 20), 12, Ct);
        Assert.Equal((new DateOnly(2025, 4, 1), 12), _finance.LastMonthlyRequest);

        await AssertCodeAsync("finance.history-range", () => AsFinancial().GetMonthlyTotalsAsync(null, 0, Ct));
        await AssertCodeAsync("finance.history-range", () => AsFinancial().GetMonthlyTotalsAsync(null, 13, Ct));
    }

    [Fact]
    public async Task Payments_default_to_current_month_and_limit_the_range()
    {
        await AsFinancial().ListPaymentsAsync(new PaymentListQuery(), Ct);
        Assert.Equal((new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 30), Today), _finance.LastPaymentsRequest);

        await AssertCodeAsync("finance.range", () => AsFinancial().ListPaymentsAsync(new PaymentListQuery { From = Today, To = Today.AddDays(-1) }, Ct));
        await AssertCodeAsync("finance.range", () => AsFinancial().ListPaymentsAsync(new PaymentListQuery { From = Today, To = Today.AddDays(367) }, Ct));
    }

    [Fact]
    public async Task Billable_appointments_are_fetched_in_agenda_windows_and_exclude_cancelled_and_charged()
    {
        var start = new DateOnly(2026, 6, 1);
        var end = start.AddDays(149); // 150 dias → janelas de 62 + 62 + 26
        var open = AppointmentDto(new DateTime(2026, 9, 10, 12, 0, 0, DateTimeKind.Utc), AppointmentStatus.Completed);
        var cancelled = AppointmentDto(new DateTime(2026, 9, 11, 12, 0, 0, DateTimeKind.Utc), AppointmentStatus.Cancelled);
        var charged = AppointmentDto(new DateTime(2026, 9, 12, 12, 0, 0, DateTimeKind.Utc), AppointmentStatus.Completed);
        var newest = AppointmentDto(new DateTime(2026, 10, 20, 12, 0, 0, DateTimeKind.Utc), AppointmentStatus.NoShow);
        _appointments.Result.AddRange([open, cancelled, charged, open, newest]); // "open" repetido simula sobreposição de janelas
        _finance.ChargedAppointments.Add(charged.Id);

        var billable = await AsFinancial().ListBillableAppointmentsAsync(start, end, Ct);

        Assert.Equal([newest.Id, open.Id], billable.Select(a => a.Id));
        Assert.Equal(3, _appointments.Calls.Count);
        Assert.Equal(BusinessCalendar.StartOfDay(start), _appointments.Calls[0].From);
        Assert.Equal(BusinessCalendar.StartOfDay(end.AddDays(1)), _appointments.Calls[^1].To);
        Assert.All(_appointments.Calls.Zip(_appointments.Calls.Skip(1)), pair => Assert.Equal(pair.First.To, pair.Second.From));

        await AssertCodeAsync("finance.billable-range", () => AsFinancial().ListBillableAppointmentsAsync(start, start.AddDays(181), Ct));
    }

    private static async Task AssertCodeAsync(string code, Func<Task> action) =>
        Assert.Equal(code, (await Assert.ThrowsAsync<BusinessRuleException>(action)).Code);

    private static AppointmentDto AppointmentDto(DateTime startsAtUtc, AppointmentStatus status) => new(
        Guid.NewGuid(), Guid.NewGuid(), "Paciente", Guid.NewGuid(), "Profissional", startsAtUtc, startsAtUtc.AddMinutes(50), 50,
        AppointmentModality.Online, status, 200m, null, null, null, null, new AppointmentPermissionsDto(false, false, false));

    private sealed class FakeFinance : IChargeRepository, IFinanceQueries
    {
        public List<AppointmentForBilling> Appointments { get; } = [];

        public List<Charge> Charges { get; } = [];

        public List<Payment> Payments { get; } = [];

        public HashSet<Guid> ChargedAppointments { get; } = [];

        public (DateOnly Start, DateOnly End, DateOnly Today)? LastSummaryRequest { get; private set; }

        public Task<Charge?> FindAsync(Guid id, CancellationToken cancellationToken) => Task.FromResult(Charges.SingleOrDefault(c => c.Id == id));

        public Task<bool> HasActiveChargeAsync(Guid appointmentId, CancellationToken cancellationToken) =>
            Task.FromResult(Charges.Any(c => c.AppointmentId == appointmentId && c.Status != ChargeStatus.Cancelled));

        public void Add(Charge charge) => Charges.Add(charge);

        public void AddPayment(Payment payment) => Payments.Add(payment);

        public Task<AppointmentForBilling?> FindAppointmentAsync(Guid appointmentId, CancellationToken cancellationToken) =>
            Task.FromResult(Appointments.SingleOrDefault(a => a.Id == appointmentId));

        public Task<PagedResult<ChargeDto>> ListChargesAsync(ChargeListQuery query, DateOnly today, CancellationToken cancellationToken) =>
            Task.FromResult(new PagedResult<ChargeDto>(Charges.Select(c => ToDto(c, today)).ToList(), 1, 20, Charges.Count));

        public Task<ChargeDto?> GetChargeAsync(Guid id, DateOnly today, CancellationToken cancellationToken) =>
            Task.FromResult(Charges.Where(c => c.Id == id).Select(c => ToDto(c, today)).SingleOrDefault());

        public Task<FinanceSummaryDto> GetSummaryAsync(DateOnly periodStart, DateOnly periodEnd, DateOnly today, CancellationToken cancellationToken)
        {
            LastSummaryRequest = (periodStart, periodEnd, today);
            var empty = new AgingBucketDto(0, 0);
            return Task.FromResult(new FinanceSummaryDto(periodStart, periodEnd, 0, 0, 0, 0, 0, 0, [], 0, new OpenBalanceAgingDto(empty, empty, empty, empty)));
        }

        public (DateOnly FirstMonth, int Months)? LastMonthlyRequest { get; private set; }

        public (DateOnly From, DateOnly To, DateOnly Today)? LastPaymentsRequest { get; private set; }

        public Task<IReadOnlyList<MonthlyTotalsDto>> GetMonthlyTotalsAsync(DateOnly firstMonth, int months, CancellationToken cancellationToken)
        {
            LastMonthlyRequest = (firstMonth, months);
            return Task.FromResult<IReadOnlyList<MonthlyTotalsDto>>([]);
        }

        public Task<PagedResult<PaymentListItemDto>> ListPaymentsAsync(PaymentListQuery query, DateOnly periodStart, DateOnly periodEnd, DateOnly today, CancellationToken cancellationToken)
        {
            LastPaymentsRequest = (periodStart, periodEnd, today);
            return Task.FromResult(new PagedResult<PaymentListItemDto>([], 1, 20, 0));
        }

        public Task<IReadOnlyList<Guid>> ChargedAppointmentIdsAsync(IReadOnlyCollection<Guid> appointmentIds, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<Guid>>(appointmentIds.Where(ChargedAppointments.Contains).ToList());

        private static ChargeDto ToDto(Charge c, DateOnly today) => new(
            c.Id, c.AppointmentId, default, c.PatientId, "Paciente", "11999999999", "Profissional", c.Amount, c.PaidAmount, c.Balance,
            c.DueDate, c.Description, c.EffectiveStatus(today), c.StatusReason, c.CreatedAtUtc, []);
    }

    private sealed class FakeAppointments : IAppointmentService
    {
        public List<AppointmentDto> Result { get; } = [];

        public List<(DateTimeOffset From, DateTimeOffset To)> Calls { get; } = [];

        public Task<IReadOnlyList<AppointmentDto>> ListAsync(AppointmentRangeQuery query, CancellationToken cancellationToken)
        {
            Calls.Add((query.From!.Value, query.To!.Value));
            return Task.FromResult<IReadOnlyList<AppointmentDto>>(Calls.Count == 1 ? Result : []);
        }

        public Task<PagedResult<AppointmentDto>> ListForPatientAsync(Guid patientId, int? page, int? pageSize, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<AppointmentDto> GetAsync(Guid id, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<AppointmentDto> CreateAsync(CreateAppointmentRequest request, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<AppointmentDto> UpdateAsync(Guid id, UpdateAppointmentRequest request, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<AppointmentDto> ConfirmAsync(Guid id, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<AppointmentDto> CancelAsync(Guid id, string reason, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<AppointmentDto> CompleteAsync(Guid id, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<AppointmentDto> MarkNoShowAsync(Guid id, CancellationToken cancellationToken) => throw new NotSupportedException();
    }
}
