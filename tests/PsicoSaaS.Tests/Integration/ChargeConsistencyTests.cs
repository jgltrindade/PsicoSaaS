using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PsicoSaaS.Application.Appointments;
using PsicoSaaS.Application.Finance;
using PsicoSaaS.Application.WhatsApp;
using PsicoSaaS.Domain.Entities;
using PsicoSaaS.Domain.Enums;
using PsicoSaaS.Infrastructure.Persistence;
using PsicoSaaS.Tests.Integration.Infrastructure;
using static PsicoSaaS.Tests.Integration.Infrastructure.ApiTestClient;
using static PsicoSaaS.Tests.Integration.Infrastructure.ClinicScenario;

namespace PsicoSaaS.Tests.Integration;

/// <summary>Achado M4: consulta e cobrança permanecem coerentes em cancelamento, falta e remarcação.</summary>
[Collection(MySqlTestGroup.Name)]
public sealed class ChargeConsistencyTests(PsicoSaaSApiFactory factory)
{
    private static readonly TimeZoneInfo SaoPaulo = TimeZoneInfo.FindSystemTimeZoneById("America/Sao_Paulo");

    private readonly HttpClient _client = factory.CreateApiClient();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed record Setup(ClinicScenario Clinic, Guid PatientId);

    private async Task<Setup> CreateSetupAsync()
    {
        var clinic = await ClinicScenario.CreateAsync(_client);
        var patient = await CreatePatientAsync(_client, clinic.Receptionist, "Paciente Financeiro", [clinic.Psychologist.Session.User.Id]);
        return new Setup(clinic, patient.Id);
    }

    private static object Schedule(Guid patientId, Guid professionalId, DateTimeOffset startsAt, decimal price) => new
    {
        patientId,
        professionalUserId = professionalId,
        startsAt,
        durationMinutes = 50,
        modality = "InPerson",
        price,
    };

    private async Task<AppointmentDto> ScheduleAsync(Setup setup, DateTimeOffset startsAt, decimal price = 200m) =>
        await ReadAsync<AppointmentDto>(await _client.SendAsync(HttpMethod.Post, "/api/appointments", setup.Clinic.Receptionist.AccessToken,
            body: Schedule(setup.PatientId, setup.Clinic.Psychologist.Session.User.Id, startsAt, price)), HttpStatusCode.Created);

    private async Task<HttpResponseMessage> RescheduleAsync(Setup setup, AppointmentDto appointment, DateTimeOffset startsAt, decimal price) =>
        await _client.SendAsync(HttpMethod.Put, $"/api/appointments/{appointment.Id}", setup.Clinic.Receptionist.AccessToken,
            body: Schedule(setup.PatientId, setup.Clinic.Psychologist.Session.User.Id, startsAt, price));

    private async Task<ChargeDto> ChargeAsync(Setup setup, Guid appointmentId, object? extra = null) =>
        await ReadAsync<ChargeDto>(await _client.SendAsync(HttpMethod.Post, "/api/charges", setup.Clinic.Financial.AccessToken,
            body: extra ?? new { appointmentId }), HttpStatusCode.Created);

    private async Task<ChargeDto> GetChargeAsync(Setup setup, Guid chargeId) =>
        await ReadAsync<ChargeDto>(await _client.SendAsync(HttpMethod.Get, $"/api/charges/{chargeId}", setup.Clinic.Financial.AccessToken));

    private async Task<HttpResponseMessage> CancelAppointmentAsync(Setup setup, Guid appointmentId) =>
        await _client.SendAsync(HttpMethod.Post, $"/api/appointments/{appointmentId}/cancel", setup.Clinic.Receptionist.AccessToken,
            body: new { reason = "Paciente desmarcou" });

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response, HttpStatusCode expected = HttpStatusCode.OK)
    {
        Assert.Equal(expected, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<T>(Json, Ct))!;
    }

    private static async Task AssertCodeAsync(HttpResponseMessage response, string code)
    {
        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>(Json, Ct);
        Assert.Equal(code, problem!.Extensions["code"]?.ToString());
    }

    private static DateOnly LocalDate(DateTimeOffset instant) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(instant, SaoPaulo).DateTime);

    private static DateTimeOffset FutureSlot(int days, int hour = 10) =>
        new DateTimeOffset(DateTime.UtcNow.Date.AddDays(days).AddHours(hour + 3), TimeSpan.Zero);

    [MySqlFact]
    public async Task Cancelling_appointment_cancels_its_pending_charge_and_keeps_history()
    {
        var setup = await CreateSetupAsync();
        var appointment = await ScheduleAsync(setup, FutureSlot(5));
        var charge = await ChargeAsync(setup, appointment.Id);

        Assert.Equal(HttpStatusCode.OK, (await CancelAppointmentAsync(setup, appointment.Id)).StatusCode);

        var after = await GetChargeAsync(setup, charge.Id);
        Assert.Equal(ChargeStatus.Cancelled, after.Status);
        Assert.Equal(Charge.CancelledWithAppointmentReason, after.StatusReason);
        Assert.Equal(charge.Amount, after.Amount); // o registro continua, só muda a situação

        await AssertCodeAsync(await _client.SendAsync(HttpMethod.Post, $"/api/charges/{charge.Id}/send-whatsapp", setup.Clinic.Financial.AccessToken),
            "whatsapp.charge-closed");
        await AssertCodeAsync(await _client.SendAsync(HttpMethod.Post, "/api/charges", setup.Clinic.Financial.AccessToken,
            body: new { appointmentId = appointment.Id }), "charge.appointment-cancelled");

        await using var scope = factory.Services.CreateAsyncScope();
        var actions = await scope.ServiceProvider.GetRequiredService<AppDbContext>().AuditLogs
            .IgnoreQueryFilters([AppDbContext.TenantFilter])
            .Where(a => a.EntityId == charge.Id.ToString())
            .Select(a => a.Action)
            .ToListAsync(Ct);
        Assert.Contains("charge.cancelled-with-appointment", actions);
    }

    [MySqlFact]
    public async Task Appointment_with_payment_cannot_be_cancelled_until_the_charge_is_refunded()
    {
        var setup = await CreateSetupAsync();
        var appointment = await ScheduleAsync(setup, FutureSlot(6));
        var charge = await ChargeAsync(setup, appointment.Id);
        await _client.SendAsync(HttpMethod.Post, $"/api/charges/{charge.Id}/payments", setup.Clinic.Financial.AccessToken, body: new { amount = 50m, method = "Pix" });

        await AssertCodeAsync(await CancelAppointmentAsync(setup, appointment.Id), "appointment.charge-paid");
        var unchanged = await ReadAsync<AppointmentDto>(await _client.SendAsync(HttpMethod.Get, $"/api/appointments/{appointment.Id}", setup.Clinic.Receptionist.AccessToken));
        Assert.Equal(AppointmentStatus.Scheduled, unchanged.Status);

        await _client.SendAsync(HttpMethod.Post, $"/api/charges/{charge.Id}/refund", setup.Clinic.Financial.AccessToken, body: new { reason = "Devolução ao paciente" });
        Assert.Equal(HttpStatusCode.OK, (await CancelAppointmentAsync(setup, appointment.Id)).StatusCode);

        var refunded = await GetChargeAsync(setup, charge.Id);
        Assert.Equal(ChargeStatus.Refunded, refunded.Status);
        Assert.Equal(50m, Assert.Single(refunded.Payments).Amount); // histórico financeiro preservado
    }

    [MySqlFact]
    public async Task Reminder_is_refused_for_a_cancelled_appointment_even_with_legacy_open_charge()
    {
        var setup = await CreateSetupAsync();
        var appointment = await ScheduleAsync(setup, FutureSlot(7));
        var charge = await ChargeAsync(setup, appointment.Id);
        await _client.SendAsync(HttpMethod.Post, $"/api/charges/{charge.Id}/payments", setup.Clinic.Financial.AccessToken, body: new { amount = 20m, method = "Pix" });

        // Dado anterior à regra (consulta cancelada direto no banco, cobrança parcialmente paga em aberto).
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<AppDbContext>().Database
                .ExecuteSqlAsync($"UPDATE Appointments SET Status = 'Cancelled' WHERE Id = {appointment.Id.ToString()}", Ct);
        }

        await AssertCodeAsync(await _client.SendAsync(HttpMethod.Post, $"/api/charges/{charge.Id}/send-whatsapp", setup.Clinic.Financial.AccessToken),
            "whatsapp.appointment-cancelled");
    }

    [MySqlFact]
    public async Task No_show_keeps_the_charge_and_reminders_allowed()
    {
        var setup = await CreateSetupAsync();
        var appointment = await ScheduleAsync(setup, DateTimeOffset.UtcNow.AddDays(-1));
        var charge = await ChargeAsync(setup, appointment.Id, new { appointmentId = appointment.Id, dueDate = LocalDate(DateTimeOffset.UtcNow.AddDays(10)) });

        var noShow = await ReadAsync<AppointmentDto>(await _client.SendAsync(HttpMethod.Post, $"/api/appointments/{appointment.Id}/no-show", setup.Clinic.Receptionist.AccessToken));
        Assert.Equal(AppointmentStatus.NoShow, noShow.Status);

        Assert.Equal(ChargeStatus.Pending, (await GetChargeAsync(setup, charge.Id)).Status);
        var reminder = await ReadAsync<WhatsAppMessageDto>(await _client.SendAsync(HttpMethod.Post, $"/api/charges/{charge.Id}/send-whatsapp", setup.Clinic.Financial.AccessToken));
        Assert.Equal(WhatsAppMessageStatus.Simulated, reminder.Status);
    }

    [MySqlFact]
    public async Task Rescheduling_moves_default_due_date_and_price_of_an_unpaid_charge()
    {
        var setup = await CreateSetupAsync();
        var original = FutureSlot(8);
        var appointment = await ScheduleAsync(setup, original, price: 200m);
        var charge = await ChargeAsync(setup, appointment.Id);
        Assert.Equal((200m, LocalDate(original)), (charge.Amount, charge.DueDate));

        var moved = FutureSlot(10);
        Assert.Equal(HttpStatusCode.OK, (await RescheduleAsync(setup, appointment, moved, 250m)).StatusCode);

        var after = await GetChargeAsync(setup, charge.Id);
        Assert.Equal(250m, after.Amount);
        Assert.Equal(LocalDate(moved), after.DueDate);
        Assert.Equal(Charge.DefaultDescription(LocalDate(moved)), after.Description);
    }

    [MySqlFact]
    public async Task Rescheduling_preserves_manually_adjusted_amount_and_due_date()
    {
        var setup = await CreateSetupAsync();
        var appointment = await ScheduleAsync(setup, FutureSlot(9), price: 200m);
        var customDue = LocalDate(FutureSlot(30));
        var charge = await ChargeAsync(setup, appointment.Id, new { appointmentId = appointment.Id, amount = 180m, dueDate = customDue, description = "Pacote mensal" });

        Assert.Equal(HttpStatusCode.OK, (await RescheduleAsync(setup, appointment, FutureSlot(12), 260m)).StatusCode);

        var after = await GetChargeAsync(setup, charge.Id);
        Assert.Equal((180m, customDue, "Pacote mensal"), (after.Amount, after.DueDate, after.Description));
    }

    [MySqlFact]
    public async Task Price_of_a_paid_appointment_is_locked_but_the_date_can_change()
    {
        var setup = await CreateSetupAsync();
        var original = FutureSlot(11);
        var appointment = await ScheduleAsync(setup, original, price: 200m);
        var charge = await ChargeAsync(setup, appointment.Id);
        await _client.SendAsync(HttpMethod.Post, $"/api/charges/{charge.Id}/payments", setup.Clinic.Financial.AccessToken, body: new { amount = 200m, method = "Cash" });

        await AssertCodeAsync(await RescheduleAsync(setup, appointment, original, 300m), "appointment.price-locked");

        Assert.Equal(HttpStatusCode.OK, (await RescheduleAsync(setup, appointment, FutureSlot(13), 200m)).StatusCode);
        var after = await GetChargeAsync(setup, charge.Id);
        Assert.Equal((ChargeStatus.Paid, 200m, LocalDate(original)), (after.Status, after.Amount, after.DueDate));
    }

    [MySqlFact]
    public async Task Changing_price_to_zero_cancels_the_unpaid_charge()
    {
        var setup = await CreateSetupAsync();
        var slot = FutureSlot(14);
        var appointment = await ScheduleAsync(setup, slot, price: 150m);
        var charge = await ChargeAsync(setup, appointment.Id);

        Assert.Equal(HttpStatusCode.OK, (await RescheduleAsync(setup, appointment, slot, 0m)).StatusCode);

        var after = await GetChargeAsync(setup, charge.Id);
        Assert.Equal(ChargeStatus.Cancelled, after.Status);
        Assert.Equal(Charge.CancelledZeroPriceReason, after.StatusReason);
    }
}
