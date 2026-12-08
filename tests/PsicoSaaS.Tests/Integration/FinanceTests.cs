using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc;
using PsicoSaaS.Application.Appointments;
using PsicoSaaS.Application.Common;
using PsicoSaaS.Application.Finance;
using PsicoSaaS.Domain.Entities;
using PsicoSaaS.Tests.Integration.Infrastructure;
using static PsicoSaaS.Tests.Integration.Infrastructure.ApiTestClient;
using static PsicoSaaS.Tests.Integration.Infrastructure.ClinicScenario;

namespace PsicoSaaS.Tests.Integration;

[Collection(MySqlTestGroup.Name)]
public sealed class FinanceTests(PsicoSaaSApiFactory factory)
{
    private readonly HttpClient _client = factory.CreateApiClient();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed record Setup(ClinicScenario Clinic, Guid PatientId, AppointmentDto Appointment);

    /// <summary>Consulta futura (17h, horário de Brasília) de R$ 250,00 para um paciente vinculado ao Psicólogo 1.</summary>
    private async Task<Setup> CreateSetupAsync(DateTimeOffset? startsAt = null)
    {
        var clinic = await ClinicScenario.CreateAsync(_client);
        var patient = await CreatePatientAsync(_client, clinic.Receptionist, "Paciente Financeiro", [clinic.Psychologist.Session.User.Id]);
        var appointment = await CreateAppointmentAsync(clinic, patient.Id, startsAt ?? new DateTimeOffset(2030, 3, 4, 17, 0, 0, TimeSpan.FromHours(-3)));
        return new Setup(clinic, patient.Id, appointment);
    }

    private async Task<AppointmentDto> CreateAppointmentAsync(ClinicScenario clinic, Guid patientId, DateTimeOffset startsAt, TestSession? professional = null)
    {
        var response = await _client.SendAsync(HttpMethod.Post, "/api/appointments", clinic.Receptionist.AccessToken, body: new
        {
            patientId,
            professionalUserId = (professional ?? clinic.Psychologist).Session.User.Id,
            startsAt,
            durationMinutes = 50,
            modality = "InPerson",
            price = 250m,
        });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<AppointmentDto>(Json, Ct))!;
    }

    private async Task<HttpResponseMessage> CreateChargeAsync(TestSession session, object body) =>
        await _client.SendAsync(HttpMethod.Post, "/api/charges", session.AccessToken, body: body);

    private async Task<ChargeDto> CreateChargeOkAsync(TestSession session, object body) =>
        await ReadAsync<ChargeDto>(await CreateChargeAsync(session, body), HttpStatusCode.Created);

    private async Task<HttpResponseMessage> PayAsync(TestSession session, Guid chargeId, decimal amount, string method = "Pix", string? paidOn = null) =>
        await _client.SendAsync(HttpMethod.Post, $"/api/charges/{chargeId}/payments", session.AccessToken, body: new { amount, method, paidOn });

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response, HttpStatusCode expected = HttpStatusCode.OK)
    {
        Assert.Equal(expected, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<T>(Json, Ct))!;
    }

    private static async Task<string?> DetailAsync(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<ProblemDetails>(Ct))?.Detail;

    [MySqlFact]
    public async Task Financial_creates_charge_with_defaults_from_appointment()
    {
        var setup = await CreateSetupAsync();

        var charge = await CreateChargeOkAsync(setup.Clinic.Financial, new { appointmentId = setup.Appointment.Id });

        Assert.Equal(250m, charge.Amount);
        Assert.Equal(250m, charge.Balance);
        Assert.Equal(new DateOnly(2030, 3, 4), charge.DueDate);
        Assert.Equal("Consulta de 04/03/2030", charge.Description);
        Assert.Equal(ChargeStatus.Pending, charge.Status);
        Assert.Equal("Paciente Financeiro", charge.PatientName);
        Assert.Equal("Membro psi1", charge.ProfessionalName);
    }

    [MySqlFact]
    public async Task Cancelled_appointment_does_not_generate_charge_and_duplicates_are_blocked()
    {
        var setup = await CreateSetupAsync();
        var other = await CreateAppointmentAsync(setup.Clinic, setup.PatientId, new DateTimeOffset(2030, 3, 5, 17, 0, 0, TimeSpan.FromHours(-3)));
        await _client.SendAsync(HttpMethod.Post, $"/api/appointments/{other.Id}/cancel", setup.Clinic.Receptionist.AccessToken, body: new { reason = "Paciente desmarcou" });

        var forCancelled = await CreateChargeAsync(setup.Clinic.Financial, new { appointmentId = other.Id });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, forCancelled.StatusCode);
        Assert.Equal("Consulta cancelada não gera cobrança.", await DetailAsync(forCancelled));

        var first = await CreateChargeOkAsync(setup.Clinic.Financial, new { appointmentId = setup.Appointment.Id });
        var duplicate = await CreateChargeAsync(setup.Clinic.Owner, new { appointmentId = setup.Appointment.Id });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, duplicate.StatusCode);

        // Ação explícita: cancelar a cobrança existente libera uma nova.
        var cancel = await _client.SendAsync(HttpMethod.Post, $"/api/charges/{first.Id}/cancel", setup.Clinic.Financial.AccessToken, body: new { reason = "Valor incorreto" });
        Assert.Equal(ChargeStatus.Cancelled, (await ReadAsync<ChargeDto>(cancel)).Status);
        await CreateChargeOkAsync(setup.Clinic.Financial, new { appointmentId = setup.Appointment.Id, amount = 230m });
    }

    [MySqlFact]
    public async Task Partial_and_full_payments_update_balance_and_status()
    {
        var setup = await CreateSetupAsync();
        var financial = setup.Clinic.Financial;
        var charge = await CreateChargeOkAsync(financial, new { appointmentId = setup.Appointment.Id });

        var partial = await ReadAsync<ChargeDto>(await PayAsync(financial, charge.Id, 100m));
        Assert.Equal(ChargeStatus.PartiallyPaid, partial.Status);
        Assert.Equal(150m, partial.Balance);

        var exceeds = await PayAsync(financial, charge.Id, 150.01m);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, exceeds.StatusCode);
        Assert.Contains("excede o saldo", await DetailAsync(exceeds), StringComparison.Ordinal);

        var paid = await ReadAsync<ChargeDto>(await PayAsync(financial, charge.Id, 150m, "CreditCard"));
        Assert.Equal(ChargeStatus.Paid, paid.Status);
        Assert.Equal(0m, paid.Balance);
        Assert.Equal(250m, paid.PaidAmount);
        Assert.Equal(2, paid.Payments.Count);
        Assert.Equal(PaymentMethod.CreditCard, paid.Payments[^1].Method);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await PayAsync(financial, charge.Id, 1m)).StatusCode);

        var cancelPaid = await _client.SendAsync(HttpMethod.Post, $"/api/charges/{charge.Id}/cancel", financial.AccessToken, body: new { reason = "tentativa" });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, cancelPaid.StatusCode);
    }

    [MySqlFact]
    public async Task Payment_validation_rejects_future_date_and_invalid_amount()
    {
        var setup = await CreateSetupAsync();
        var charge = await CreateChargeOkAsync(setup.Clinic.Financial, new { appointmentId = setup.Appointment.Id });

        var future = await PayAsync(setup.Clinic.Financial, charge.Id, 10m, paidOn: DateOnly.FromDateTime(DateTime.UtcNow.AddDays(3)).ToString("yyyy-MM-dd"));
        Assert.Equal("A data do pagamento não pode ser futura.", await DetailAsync(future));

        Assert.Equal(HttpStatusCode.BadRequest, (await PayAsync(setup.Clinic.Financial, charge.Id, 0m)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await PayAsync(setup.Clinic.Financial, charge.Id, 10m, method: "Bitcoin")).StatusCode);
    }

    [MySqlFact]
    public async Task Overdue_is_derived_from_due_date_and_filterable()
    {
        var setup = await CreateSetupAsync();
        var financial = setup.Clinic.Financial;
        var past = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-10)).ToString("yyyy-MM-dd");
        var overdue = await CreateChargeOkAsync(financial, new { appointmentId = setup.Appointment.Id, dueDate = past });
        Assert.Equal(ChargeStatus.Overdue, overdue.Status);

        var second = await CreateAppointmentAsync(setup.Clinic, setup.PatientId, new DateTimeOffset(2030, 3, 6, 17, 0, 0, TimeSpan.FromHours(-3)));
        var settled = await CreateChargeOkAsync(financial, new { appointmentId = second.Id, dueDate = past });
        await PayAsync(financial, settled.Id, 250m);

        var list = await ReadAsync<PagedResult<ChargeDto>>(await _client.SendAsync(HttpMethod.Get, $"/api/charges?status=Overdue&patientId={setup.PatientId}", financial.AccessToken));
        Assert.Equal(overdue.Id, Assert.Single(list.Items).Id);

        var pending = await ReadAsync<PagedResult<ChargeDto>>(await _client.SendAsync(HttpMethod.Get, $"/api/charges?status=Pending&patientId={setup.PatientId}", financial.AccessToken));
        Assert.Empty(pending.Items);
    }

    [MySqlFact]
    public async Task Summary_reports_received_billed_open_and_overdue_amounts()
    {
        var setup = await CreateSetupAsync();
        var financial = setup.Clinic.Financial;
        var today = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(-3));
        var yesterday = today.AddDays(-1).ToString("yyyy-MM-dd");

        var paidCharge = await CreateChargeOkAsync(financial, new { appointmentId = setup.Appointment.Id, dueDate = today.ToString("yyyy-MM-dd") });
        await PayAsync(financial, paidCharge.Id, 100m, "Pix");
        await PayAsync(financial, paidCharge.Id, 150m, "Cash");

        var second = await CreateAppointmentAsync(setup.Clinic, setup.PatientId, new DateTimeOffset(2030, 3, 7, 17, 0, 0, TimeSpan.FromHours(-3)));
        var overdue = await CreateChargeOkAsync(financial, new { appointmentId = second.Id, dueDate = yesterday });
        await PayAsync(financial, overdue.Id, 50m, "Pix");

        var third = await CreateAppointmentAsync(setup.Clinic, setup.PatientId, new DateTimeOffset(2030, 3, 8, 17, 0, 0, TimeSpan.FromHours(-3)));
        var refunded = await CreateChargeOkAsync(financial, new { appointmentId = third.Id, dueDate = yesterday });
        await PayAsync(financial, refunded.Id, 250m, "Pix");
        await _client.SendAsync(HttpMethod.Post, $"/api/charges/{refunded.Id}/refund", financial.AccessToken, body: new { reason = "Estorno simulado" });

        var from = today.AddDays(-1).ToString("yyyy-MM-dd");
        var to = today.ToString("yyyy-MM-dd");
        var summary = await ReadAsync<FinanceSummaryDto>(await _client.SendAsync(HttpMethod.Get, $"/api/finance/summary?from={from}&to={to}", financial.AccessToken));

        Assert.Equal(300m, summary.ReceivedInPeriod);       // 100 + 150 + 50 (estorno não conta)
        Assert.Equal(750m, summary.BilledInPeriod);         // 3 cobranças não canceladas
        Assert.Equal(200m, summary.OpenBalance);            // saldo da vencida
        Assert.Equal(200m, summary.OverdueBalance);
        Assert.Equal(1, summary.OpenCharges);
        Assert.Equal(1, summary.OverdueCharges);
        Assert.Equal(150m, summary.ReceivedByMethod.Single(m => m.Method == PaymentMethod.Pix).Amount);
        Assert.Equal(150m, summary.ReceivedByMethod.Single(m => m.Method == PaymentMethod.Cash).Amount);
    }

    [MySqlFact]
    public async Task Concurrent_payments_cannot_exceed_balance()
    {
        var setup = await CreateSetupAsync();
        var charge = await CreateChargeOkAsync(setup.Clinic.Financial, new { appointmentId = setup.Appointment.Id });

        var responses = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => PayAsync(setup.Clinic.Financial, charge.Id, 250m)));

        Assert.Equal(1, responses.Count(r => r.StatusCode == HttpStatusCode.OK));
        Assert.All(responses.Where(r => r.StatusCode != HttpStatusCode.OK),
            r => Assert.Contains(r.StatusCode, new[] { HttpStatusCode.Conflict, HttpStatusCode.UnprocessableEntity }));

        var final = await ReadAsync<ChargeDto>(await _client.SendAsync(HttpMethod.Get, $"/api/charges/{charge.Id}", setup.Clinic.Financial.AccessToken));
        Assert.Equal(250m, final.PaidAmount);
        Assert.Single(final.Payments);
    }

    [MySqlFact]
    public async Task Only_owner_admin_and_financial_access_finance()
    {
        var setup = await CreateSetupAsync();
        var charge = await CreateChargeOkAsync(setup.Clinic.Owner, new { appointmentId = setup.Appointment.Id });

        foreach (var session in new[] { setup.Clinic.Receptionist, setup.Clinic.Psychologist })
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await _client.SendAsync(HttpMethod.Get, "/api/charges", session.AccessToken)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await _client.SendAsync(HttpMethod.Get, $"/api/charges/{charge.Id}", session.AccessToken)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await PayAsync(session, charge.Id, 10m)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await _client.SendAsync(HttpMethod.Get, "/api/finance/summary", session.AccessToken)).StatusCode);
        }

        Assert.Equal(HttpStatusCode.OK, (await _client.SendAsync(HttpMethod.Get, "/api/charges", setup.Clinic.ClinicAdmin.AccessToken)).StatusCode);
    }

    [MySqlFact]
    public async Task Other_tenant_cannot_read_pay_or_bill_charges()
    {
        var setup = await CreateSetupAsync();
        var charge = await CreateChargeOkAsync(setup.Clinic.Financial, new { appointmentId = setup.Appointment.Id });
        var otherTenant = await RegisterAsync(_client);

        Assert.Equal(HttpStatusCode.NotFound, (await _client.SendAsync(HttpMethod.Get, $"/api/charges/{charge.Id}", otherTenant.AccessToken)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await PayAsync(otherTenant, charge.Id, 10m)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _client.SendAsync(HttpMethod.Post, $"/api/charges/{charge.Id}/cancel", otherTenant.AccessToken,
            body: new { reason = "invasão" })).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await CreateChargeAsync(otherTenant, new { appointmentId = setup.Appointment.Id })).StatusCode);

        var list = await ReadAsync<PagedResult<ChargeDto>>(await _client.SendAsync(HttpMethod.Get, "/api/charges", otherTenant.AccessToken));
        Assert.DoesNotContain(list.Items, c => c.Id == charge.Id);
    }

    [MySqlFact]
    public async Task Billable_appointments_exclude_cancelled_and_already_charged()
    {
        var setup = await CreateSetupAsync();
        var second = await CreateAppointmentAsync(setup.Clinic, setup.PatientId, new DateTimeOffset(2030, 3, 4, 18, 0, 0, TimeSpan.FromHours(-3)));
        var third = await CreateAppointmentAsync(setup.Clinic, setup.PatientId, new DateTimeOffset(2030, 3, 4, 19, 0, 0, TimeSpan.FromHours(-3)));
        await CreateChargeOkAsync(setup.Clinic.Financial, new { appointmentId = second.Id });
        await _client.SendAsync(HttpMethod.Post, $"/api/appointments/{third.Id}/cancel", setup.Clinic.Receptionist.AccessToken, body: new { reason = "Desmarcada" });

        var billable = await ReadAsync<List<AppointmentDto>>(await _client.SendAsync(HttpMethod.Get,
            "/api/finance/billable-appointments?from=2030-03-04&to=2030-03-04", setup.Clinic.Financial.AccessToken));

        Assert.Equal(setup.Appointment.Id, Assert.Single(billable).Id);

        // Período maior que a janela da agenda (62 dias) é dividido internamente; acima de 180 dias é recusado.
        var wide = await ReadAsync<List<AppointmentDto>>(await _client.SendAsync(HttpMethod.Get,
            "/api/finance/billable-appointments?from=2030-01-15&to=2030-04-15", setup.Clinic.Financial.AccessToken));
        Assert.Equal(setup.Appointment.Id, Assert.Single(wide).Id);

        var tooWide = await _client.SendAsync(HttpMethod.Get,
            "/api/finance/billable-appointments?from=2030-01-01&to=2030-12-31", setup.Clinic.Financial.AccessToken);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, tooWide.StatusCode);
    }

    private static DateOnly TodayInBrazil => DateOnly.FromDateTime(DateTime.UtcNow.AddHours(-3));

    private static string Iso(DateOnly date) => date.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

    private async Task<PagedResult<T>> GetPageAsync<T>(TestSession session, string url) =>
        await ReadAsync<PagedResult<T>>(await _client.SendAsync(HttpMethod.Get, url, session.AccessToken));

    [MySqlFact]
    public async Task Charge_list_filters_open_professional_and_patient_name_and_sorts_oldest_first()
    {
        var setup = await CreateSetupAsync();
        var clinic = setup.Clinic;
        var financial = clinic.Financial;
        var today = TodayInBrazil;
        var other = await CreatePatientAsync(_client, clinic.Receptionist, "Beatriz Filtro", [clinic.OtherPsychologist.Session.User.Id]);

        var overdue = await CreateChargeOkAsync(financial, new { appointmentId = setup.Appointment.Id, dueDate = Iso(today.AddDays(-10)) });
        var upcomingAppointment = await CreateAppointmentAsync(clinic, setup.PatientId, new DateTimeOffset(2030, 3, 5, 17, 0, 0, TimeSpan.FromHours(-3)));
        var upcoming = await CreateChargeOkAsync(financial, new { appointmentId = upcomingAppointment.Id, dueDate = Iso(today.AddDays(5)) });
        var paidAppointment = await CreateAppointmentAsync(clinic, setup.PatientId, new DateTimeOffset(2030, 3, 6, 17, 0, 0, TimeSpan.FromHours(-3)));
        var paid = await CreateChargeOkAsync(financial, new { appointmentId = paidAppointment.Id, dueDate = Iso(today.AddDays(-3)) });
        await PayAsync(financial, paid.Id, 250m);
        var otherAppointment = await CreateAppointmentAsync(clinic, other.Id, new DateTimeOffset(2030, 3, 7, 17, 0, 0, TimeSpan.FromHours(-3)), clinic.OtherPsychologist);
        var oldest = await CreateChargeOkAsync(financial, new { appointmentId = otherAppointment.Id, dueDate = Iso(today.AddDays(-20)) });

        var open = await GetPageAsync<ChargeDto>(financial, "/api/charges?open=true&sort=DueDateAsc");
        Assert.Equal([oldest.Id, overdue.Id, upcoming.Id], open.Items.Select(c => c.Id));
        Assert.Equal(3, open.TotalCount);

        var all = await GetPageAsync<ChargeDto>(financial, "/api/charges");
        Assert.Equal([upcoming.Id, paid.Id, overdue.Id, oldest.Id], all.Items.Select(c => c.Id));

        var byProfessional = await GetPageAsync<ChargeDto>(financial, $"/api/charges?professionalUserId={clinic.OtherPsychologist.Session.User.Id}");
        Assert.Equal(oldest.Id, Assert.Single(byProfessional.Items).Id);

        var byName = await GetPageAsync<ChargeDto>(financial, "/api/charges?search=Filtro");
        Assert.Equal("Beatriz Filtro", Assert.Single(byName.Items).PatientName);

        var tooLong = await _client.SendAsync(HttpMethod.Get, $"/api/charges?search={new string('a', 101)}", financial.AccessToken);
        Assert.Equal(HttpStatusCode.BadRequest, tooLong.StatusCode);
    }

    [MySqlFact]
    public async Task Summary_splits_open_balance_by_days_overdue_and_counts_patients()
    {
        var setup = await CreateSetupAsync();
        var clinic = setup.Clinic;
        var financial = clinic.Financial;
        var today = TodayInBrazil;
        var other = await CreatePatientAsync(_client, clinic.Receptionist, "Outro Paciente", [clinic.Psychologist.Session.User.Id]);

        async Task<ChargeDto> ChargeAsync(Guid patientId, int day, int dueOffset)
        {
            var appointment = await CreateAppointmentAsync(clinic, patientId, new DateTimeOffset(2030, 4, day, 17, 0, 0, TimeSpan.FromHours(-3)));
            return await CreateChargeOkAsync(financial, new { appointmentId = appointment.Id, dueDate = Iso(today.AddDays(dueOffset)) });
        }

        await CreateChargeOkAsync(financial, new { appointmentId = setup.Appointment.Id, dueDate = Iso(today) });   // a vencer
        var partial = await ChargeAsync(setup.PatientId, 1, -3);                                                    // 1 a 7 dias
        await PayAsync(financial, partial.Id, 50m);
        await ChargeAsync(other.Id, 2, -10);                                                                         // 8 a 30 dias
        await ChargeAsync(other.Id, 3, -40);                                                                         // mais de 30 dias
        var settled = await ChargeAsync(other.Id, 4, -15);
        await PayAsync(financial, settled.Id, 250m);

        var summary = await ReadAsync<FinanceSummaryDto>(await _client.SendAsync(HttpMethod.Get, "/api/finance/summary", financial.AccessToken));

        Assert.Equal(950m, summary.OpenBalance);
        Assert.Equal(700m, summary.OverdueBalance);
        Assert.Equal(4, summary.OpenCharges);
        Assert.Equal(2, summary.OpenPatients);
        Assert.Equal(new AgingBucketDto(250m, 1), summary.Aging.NotDue);
        Assert.Equal(new AgingBucketDto(200m, 1), summary.Aging.Late1To7);
        Assert.Equal(new AgingBucketDto(250m, 1), summary.Aging.Late8To30);
        Assert.Equal(new AgingBucketDto(250m, 1), summary.Aging.Late31Plus);
    }

    [MySqlFact]
    public async Task Monthly_totals_and_payment_list_cover_the_period_without_refunds()
    {
        var setup = await CreateSetupAsync();
        var clinic = setup.Clinic;
        var financial = clinic.Financial;
        var today = TodayInBrazil;
        var monthStart = new DateOnly(today.Year, today.Month, 1);
        var lastMonthDay = monthStart.AddDays(-5);

        var current = await CreateChargeOkAsync(financial, new { appointmentId = setup.Appointment.Id, dueDate = Iso(today) });
        await PayAsync(financial, current.Id, 100m, "Pix");
        await PayAsync(financial, current.Id, 150m, "Cash");

        var previousAppointment = await CreateAppointmentAsync(clinic, setup.PatientId, new DateTimeOffset(2030, 3, 5, 17, 0, 0, TimeSpan.FromHours(-3)));
        var previous = await CreateChargeOkAsync(financial, new { appointmentId = previousAppointment.Id, dueDate = Iso(lastMonthDay) });
        await PayAsync(financial, previous.Id, 80m, "Pix", Iso(lastMonthDay));

        var refundedAppointment = await CreateAppointmentAsync(clinic, setup.PatientId, new DateTimeOffset(2030, 3, 6, 17, 0, 0, TimeSpan.FromHours(-3)));
        var refunded = await CreateChargeOkAsync(financial, new { appointmentId = refundedAppointment.Id, dueDate = Iso(today) });
        await PayAsync(financial, refunded.Id, 250m);
        await _client.SendAsync(HttpMethod.Post, $"/api/charges/{refunded.Id}/refund", financial.AccessToken, body: new { reason = "Estorno simulado" });

        var monthly = await ReadAsync<List<MonthlyTotalsDto>>(await _client.SendAsync(HttpMethod.Get, "/api/finance/monthly?months=2", financial.AccessToken));
        Assert.Equal(
            [new MonthlyTotalsDto(monthStart.AddMonths(-1), 80m, 250m), new MonthlyTotalsDto(monthStart, 250m, 500m)],
            monthly);

        var thisMonth = await GetPageAsync<PaymentListItemDto>(financial, "/api/finance/payments");
        Assert.Equal([150m, 100m], thisMonth.Items.Select(p => p.Amount));
        Assert.All(thisMonth.Items, p =>
        {
            Assert.Equal(current.Id, p.ChargeId);
            Assert.Equal(ChargeStatus.Paid, p.ChargeStatus);
            Assert.Equal(0m, p.ChargeBalance);
            Assert.Equal("Paciente Financeiro", p.PatientName);
            Assert.Equal("Membro psi1", p.ProfessionalName);
        });

        var wider = await GetPageAsync<PaymentListItemDto>(financial, $"/api/finance/payments?from={Iso(monthStart.AddMonths(-1))}&to={Iso(today)}");
        Assert.Equal(3, wider.TotalCount);

        var otherProfessional = await GetPageAsync<PaymentListItemDto>(financial, $"/api/finance/payments?professionalUserId={clinic.OtherPsychologist.Session.User.Id}");
        Assert.Empty(otherProfessional.Items);

        var tooMany = await _client.SendAsync(HttpMethod.Get, "/api/finance/monthly?months=13", financial.AccessToken);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, tooMany.StatusCode);

        var forbidden = await _client.SendAsync(HttpMethod.Get, "/api/finance/payments", clinic.Receptionist.AccessToken);
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
    }
}
