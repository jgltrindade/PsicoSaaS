using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using PsicoSaaS.Application.Appointments;
using PsicoSaaS.Application.Common;
using PsicoSaaS.Application.Finance;
using PsicoSaaS.Application.Patients;
using PsicoSaaS.Domain.Enums;
using PsicoSaaS.Tests.Integration.Infrastructure;
using static PsicoSaaS.Tests.Integration.Infrastructure.ApiTestClient;
using static PsicoSaaS.Tests.Integration.Infrastructure.ClinicScenario;

namespace PsicoSaaS.Tests.Integration;

/// <summary>Lista de pacientes com agenda, filtros rápidos, ordenação e contagens do topo (ADR-034).</summary>
[Collection(MySqlTestGroup.Name)]
public sealed class PatientListTests(PsicoSaaSApiFactory factory)
{
    private static readonly TimeZoneInfo SaoPaulo = TimeZoneInfo.FindSystemTimeZoneById("America/Sao_Paulo");

    private readonly HttpClient _client = factory.CreateApiClient();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static DateOnly LocalDate(DateTimeOffset value) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(value, SaoPaulo).DateTime);

    private static DateOnly Today => LocalDate(DateTimeOffset.UtcNow);

    private static DateTimeOffset At(int dayOffset, int hour)
    {
        var local = Today.AddDays(dayOffset).ToDateTime(new TimeOnly(hour, 0));
        return new DateTimeOffset(local, SaoPaulo.GetUtcOffset(local));
    }

    private static string Iso(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    [MySqlFact]
    public async Task List_describes_agenda_follow_up_and_filters_within_each_role_scope()
    {
        var clinic = await ClinicScenario.CreateAsync(_client);
        var psi1 = clinic.Psychologist.Session.User.Id;
        var psi2 = clinic.OtherPsychologist.Session.User.Id;

        var scheduled = await CreatePatientAsync(_client, clinic.Receptionist, "Paciente Agendado", [psi1]);
        var missed = await CreatePatientAsync(_client, clinic.Receptionist, "Paciente Faltou", [psi1]);
        var unassigned = await CreatePatientAsync(_client, clinic.Receptionist, "Paciente Sem Vínculo");
        var inactive = await CreatePatientAsync(_client, clinic.Receptionist, "Paciente Inativo", [psi1]);
        var soon = await CreatePatientAsync(_client, clinic.Receptionist, "Paciente Em Breve", [psi2]);
        var shared = await CreatePatientAsync(_client, clinic.Receptionist, "Paciente Compartilhado", [psi1, psi2]);

        foreach (var day in new[] { -21, -14, -7 })
        {
            await CompleteAsync(clinic, await ScheduleAsync(clinic, scheduled.Id, psi1, At(day, 10)));
        }

        var next = await ScheduleAsync(clinic, scheduled.Id, psi1, At(2, 10));

        await CompleteAsync(clinic, await ScheduleAsync(clinic, missed.Id, psi1, At(-10, 11)));
        var noShow = await ScheduleAsync(clinic, missed.Id, psi1, At(-3, 11));
        await MarkAsync(clinic, noShow.Id, "no-show");

        var update = await _client.SendAsync(HttpMethod.Put, $"/api/patients/{inactive.Id}", clinic.Receptionist.AccessToken,
            body: new { fullName = "Paciente Inativo", phone = "11987654321", status = "Inactive" });
        Assert.Equal(HttpStatusCode.OK, update.StatusCode);

        // Daqui a alguns minutos: conta como "hoje" exceto perto da meia-noite de São Paulo.
        var soonStart = DateTimeOffset.UtcNow.AddMinutes(10);
        await ScheduleAsync(clinic, soon.Id, psi2, soonStart);
        var soonIsToday = LocalDate(soonStart) == Today;

        await CompleteAsync(clinic, await ScheduleAsync(clinic, shared.Id, psi2, At(-5, 10)));
        await ScheduleAsync(clinic, shared.Id, psi2, At(3, 10));

        // Recepção: agenda inteira, sem saldo.
        var all = await ListAsync(clinic.Receptionist, string.Empty);
        Assert.Equal(6, all.TotalCount);
        Assert.All(all.Items, i => Assert.Null(i.Balance));
        Assert.All(all.Items, i => Assert.True(i.IsNew));

        var a = Item(all, scheduled.Id);
        Assert.Equal(PatientFollowUp.Scheduled, a.FollowUp);
        Assert.Equal(next.Id, a.NextAppointment!.AppointmentId);
        Assert.Equal(psi1, a.NextAppointment.ProfessionalUserId);
        Assert.Equal(4, a.NextAppointment.SessionNumber);
        Assert.Equal(At(-7, 10).UtcDateTime, a.LastCompletedAtUtc);
        Assert.Equal(PatientRhythm.Weekly, a.Rhythm);
        Assert.Null(a.MissedSinceLast);

        var b = Item(all, missed.Id);
        Assert.Equal(PatientFollowUp.NoReturn, b.FollowUp);
        Assert.Null(b.NextAppointment);
        Assert.Equal(AppointmentStatus.NoShow, b.MissedSinceLast!.Status);
        Assert.Equal(At(-3, 11).UtcDateTime, b.MissedSinceLast.StartsAtUtc);
        Assert.Null(b.Rhythm);

        Assert.Equal(PatientFollowUp.NoProfessional, Item(all, unassigned.Id).FollowUp);
        Assert.Equal(PatientFollowUp.Inactive, Item(all, inactive.Id).FollowUp);
        Assert.Equal(PatientFollowUp.Scheduled, Item(all, shared.Id).FollowUp);
        Assert.Equal(At(-5, 10).UtcDateTime, Item(all, shared.Id).LastCompletedAtUtc);

        // Filtros rápidos.
        Assert.Equal([missed.Id], Ids(await ListAsync(clinic.Receptionist, "?filter=NoReturn")));
        Assert.Equal(
            new[] { scheduled.Id, soon.Id, shared.Id }.Order(),
            Ids(await ListAsync(clinic.Receptionist, "?filter=Next7Days")).Order());
        Assert.Equal(soonIsToday ? [soon.Id] : [], Ids(await ListAsync(clinic.Receptionist, "?filter=Today")));
        Assert.Equal(6, (await ListAsync(clinic.Receptionist, "?filter=New")).TotalCount);
        Assert.Equal([unassigned.Id], Ids(await ListAsync(clinic.Receptionist, "?unassigned=true")));
        Assert.Equal([missed.Id], Ids(await ListAsync(clinic.Receptionist, "?filter=NoReturn&search=faltou")));
        Assert.Empty((await ListAsync(clinic.Receptionist, "?filter=NoReturn&status=Inactive")).Items);

        // Próxima consulta primeiro; sem consulta, por nome.
        var byNext = await ListAsync(clinic.Receptionist, "?sort=NextAppointment");
        Assert.Equal(
            new[] { soon.Id, scheduled.Id, shared.Id },
            byNext.Items.Take(3).Select(i => i.Id));
        Assert.Equal(
            ["Paciente Faltou", "Paciente Inativo", "Paciente Sem Vínculo"],
            byNext.Items.Skip(3).Select(i => i.FullName));

        var byLast = await ListAsync(clinic.Receptionist, "?sort=LastAppointment");
        Assert.Equal(new[] { shared.Id, scheduled.Id, missed.Id }, byLast.Items.Take(3).Select(i => i.Id));

        var summary = await SummaryAsync(clinic.Receptionist);
        Assert.Equal(6, summary.Total);
        Assert.Equal(5, summary.Active);
        Assert.Equal(1, summary.Inactive);
        Assert.Equal(soonIsToday ? 1 : 0, summary.Today);
        Assert.Equal(3, summary.Next7Days);
        Assert.Equal(1, summary.NoReturn);
        Assert.Equal(0, summary.NoReturnOver30Days);
        Assert.Equal(6, summary.New);
        Assert.Equal(1, summary.NoProfessional);
        Assert.Null(summary.Overdue);
        Assert.Null(summary.OverdueAmount);

        var byProfessional = await SummaryAsync(clinic.Receptionist, $"?professionalUserId={psi2}");
        Assert.Equal(2, byProfessional.Total);

        // Psicólogo 1: só os próprios pacientes e só a própria agenda.
        var mine = await ListAsync(clinic.Psychologist, string.Empty);
        Assert.Equal(
            new[] { scheduled.Id, missed.Id, inactive.Id, shared.Id }.Order(),
            Ids(mine).Order());
        var sharedForPsi1 = Item(mine, shared.Id);
        Assert.Null(sharedForPsi1.LastCompletedAtUtc);
        Assert.Null(sharedForPsi1.NextAppointment);
        Assert.Equal(PatientFollowUp.NoReturn, sharedForPsi1.FollowUp);
        Assert.Equal(
            new[] { missed.Id, shared.Id }.Order(),
            Ids(await ListAsync(clinic.Psychologist, "?filter=NoReturn")).Order());

        var psychologistSummary = await SummaryAsync(clinic.Psychologist);
        Assert.Equal(4, psychologistSummary.Total);
        Assert.Equal(2, psychologistSummary.NoReturn);
        Assert.Equal(1, psychologistSummary.Next7Days);
        Assert.Equal(0, psychologistSummary.NoProfessional);
        Assert.Null(psychologistSummary.Overdue);

        // Cobranças vencidas só para papéis financeiros.
        var forbidden = await _client.SendAsync(HttpMethod.Get, "/api/patients?filter=Overdue", clinic.Receptionist.AccessToken);
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
    }

    [MySqlFact]
    public async Task Financial_roles_see_open_balances_and_overdue_patients()
    {
        var clinic = await ClinicScenario.CreateAsync(_client);
        var psi1 = clinic.Psychologist.Session.User.Id;
        var debtor = await CreatePatientAsync(_client, clinic.Receptionist, "Paciente Devedor", [psi1]);
        var clear = await CreatePatientAsync(_client, clinic.Receptionist, "Paciente Em Dia", [psi1]);

        var past = await ScheduleAsync(clinic, debtor.Id, psi1, At(-8, 9));
        var future = await ScheduleAsync(clinic, debtor.Id, psi1, At(4, 9));
        var overdue = await CreateChargeAsync(clinic.Financial, past.Id, Today.AddDays(-5));
        await CreateChargeAsync(clinic.Financial, future.Id, Today.AddDays(4));

        var pay = await _client.SendAsync(HttpMethod.Post, $"/api/charges/{overdue.Id}/payments", clinic.Financial.AccessToken,
            body: new { amount = 100m, method = "Pix" });
        Assert.Equal(HttpStatusCode.OK, pay.StatusCode);

        foreach (var session in new[] { clinic.Financial, clinic.Owner, clinic.ClinicAdmin })
        {
            var list = await ListAsync(session, string.Empty);
            Assert.Equal(new PatientBalanceDto(150m, 250m), Item(list, debtor.Id).Balance);
            Assert.Equal(new PatientBalanceDto(0m, 0m), Item(list, clear.Id).Balance);

            Assert.Equal([debtor.Id], Ids(await ListAsync(session, "?filter=Overdue")));

            var summary = await SummaryAsync(session);
            Assert.Equal(1, summary.Overdue);
            Assert.Equal(150m, summary.OverdueAmount);
        }

        Assert.All((await ListAsync(clinic.Psychologist, string.Empty)).Items, i => Assert.Null(i.Balance));
        Assert.Equal(HttpStatusCode.Forbidden,
            (await _client.SendAsync(HttpMethod.Get, "/api/patients?filter=Overdue", clinic.Psychologist.AccessToken)).StatusCode);
    }

    private static PatientListItemDto Item(PagedResult<PatientListItemDto> page, Guid id) => Assert.Single(page.Items, i => i.Id == id);

    private static List<Guid> Ids(PagedResult<PatientListItemDto> page) => page.Items.Select(i => i.Id).ToList();

    private async Task<AppointmentDto> ScheduleAsync(ClinicScenario clinic, Guid patientId, Guid professionalId, DateTimeOffset startsAt)
    {
        var response = await _client.SendAsync(HttpMethod.Post, "/api/appointments", clinic.Receptionist.AccessToken, body: new
        {
            patientId,
            professionalUserId = professionalId,
            startsAt,
            durationMinutes = 50,
            modality = "Online",
            price = 250m,
        });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<AppointmentDto>(Json, Ct))!;
    }

    private Task CompleteAsync(ClinicScenario clinic, AppointmentDto appointment) => MarkAsync(clinic, appointment.Id, "complete");

    private async Task MarkAsync(ClinicScenario clinic, Guid appointmentId, string action)
    {
        var response = await _client.SendAsync(HttpMethod.Post, $"/api/appointments/{appointmentId}/{action}", clinic.Receptionist.AccessToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    private async Task<ChargeDto> CreateChargeAsync(TestSession financial, Guid appointmentId, DateOnly dueDate)
    {
        var response = await _client.SendAsync(HttpMethod.Post, "/api/charges", financial.AccessToken,
            body: new { appointmentId, dueDate = Iso(dueDate) });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<ChargeDto>(Json, Ct))!;
    }

    private async Task<PagedResult<PatientListItemDto>> ListAsync(TestSession session, string query)
    {
        var response = await _client.SendAsync(HttpMethod.Get, $"/api/patients{query}", session.AccessToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<PagedResult<PatientListItemDto>>(Json, Ct))!;
    }

    private async Task<PatientSummaryDto> SummaryAsync(TestSession session, string query = "")
    {
        var response = await _client.SendAsync(HttpMethod.Get, $"/api/patients/summary{query}", session.AccessToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<PatientSummaryDto>(Json, Ct))!;
    }
}
