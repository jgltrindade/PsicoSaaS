using System.Net;
using System.Net.Http.Json;
using PsicoSaaS.Application.Appointments;
using PsicoSaaS.Application.Dashboard;
using PsicoSaaS.Domain.Entities;
using PsicoSaaS.Tests.Integration.Infrastructure;
using static PsicoSaaS.Tests.Integration.Infrastructure.ApiTestClient;
using static PsicoSaaS.Tests.Integration.Infrastructure.ClinicScenario;

namespace PsicoSaaS.Tests.Integration;

[Collection(MySqlTestGroup.Name)]
public sealed class DashboardTests(PsicoSaaSApiFactory factory)
{
    private static readonly TimeZoneInfo SaoPaulo = TimeZoneInfo.FindSystemTimeZoneById("America/Sao_Paulo");

    private readonly HttpClient _client = factory.CreateApiClient();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static DateTimeOffset TodayAt(int dayOffset, int hour)
    {
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, SaoPaulo).DateTime);
        var local = today.AddDays(dayOffset).ToDateTime(new TimeOnly(hour, 0));
        return new DateTimeOffset(local, SaoPaulo.GetUtcOffset(local));
    }

    private async Task<AppointmentDto> ScheduleAsync(TestSession session, Guid patientId, Guid professionalId, DateTimeOffset startsAt)
    {
        var response = await _client.SendAsync(HttpMethod.Post, "/api/appointments", session.AccessToken, body: new
        {
            patientId,
            professionalUserId = professionalId,
            startsAt,
            durationMinutes = 50,
            modality = "Online",
            price = 150m,
        });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<AppointmentDto>(Json, Ct))!;
    }

    private async Task<DashboardSummaryDto> SummaryAsync(TestSession session)
    {
        var response = await _client.SendAsync(HttpMethod.Get, "/api/dashboard/summary", session.AccessToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<DashboardSummaryDto>(Json, Ct))!;
    }

    [MySqlFact]
    public async Task Summary_is_scoped_by_role()
    {
        var clinic = await ClinicScenario.CreateAsync(_client);
        var psi1 = clinic.Psychologist.Session.User.Id;
        var psi2 = clinic.OtherPsychologist.Session.User.Id;
        var patient1 = await CreatePatientAsync(_client, clinic.Receptionist, "Paciente Psi Um", [psi1]);
        var patient2 = await CreatePatientAsync(_client, clinic.Receptionist, "Paciente Psi Dois", [psi2]);

        var today1 = await ScheduleAsync(clinic.Receptionist, patient1.Id, psi1, TodayAt(0, 12));
        await ScheduleAsync(clinic.Receptionist, patient2.Id, psi2, TodayAt(0, 13));
        await ScheduleAsync(clinic.Receptionist, patient1.Id, psi1, TodayAt(1, 10));

        var draft = await _client.SendAsync(HttpMethod.Post, $"/api/patients/{patient1.Id}/clinical-records",
            clinic.Psychologist.AccessToken, body: new { appointmentId = today1.Id, content = "Rascunho fictício de evolução." });
        Assert.Equal(HttpStatusCode.Created, draft.StatusCode);

        var psychologist = await SummaryAsync(clinic.Psychologist);
        Assert.Equal(today1.Id, Assert.Single(psychologist.TodayAppointments).Id);
        Assert.Equal(1, psychologist.UpcomingAppointments);
        Assert.Equal(1, psychologist.ActivePatients);
        Assert.Equal(1, psychologist.PendingClinicalDrafts);
        Assert.Null(psychologist.Finance);

        var other = await SummaryAsync(clinic.OtherPsychologist);
        Assert.Single(other.TodayAppointments);
        Assert.Equal(0, other.UpcomingAppointments);
        Assert.Equal(0, other.PendingClinicalDrafts);

        var receptionist = await SummaryAsync(clinic.Receptionist);
        Assert.Equal(2, receptionist.TodayAppointments.Count);
        Assert.Equal(1, receptionist.UpcomingAppointments);
        Assert.Equal(2, receptionist.ActivePatients);
        Assert.Null(receptionist.PendingClinicalDrafts);
        Assert.Null(receptionist.Finance);

        var financial = await SummaryAsync(clinic.Financial);
        Assert.NotNull(financial.Finance);
        Assert.Null(financial.PendingClinicalDrafts);

        var owner = await SummaryAsync(clinic.Owner);
        Assert.NotNull(owner.Finance);
        Assert.Null(owner.PendingClinicalDrafts);
    }

    private async Task<DashboardDayDto> DayAsync(TestSession session, string query = "")
    {
        var response = await _client.SendAsync(HttpMethod.Get, "/api/dashboard/day" + query, session.AccessToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<DashboardDayDto>(Json, Ct))!;
    }

    private async Task MarkAsync(TestSession session, Guid appointmentId, string action)
    {
        var response = await _client.SendAsync(HttpMethod.Post, $"/api/appointments/{appointmentId}/{action}", session.AccessToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    private async Task DraftAsync(TestSession psychologist, Guid patientId, Guid appointmentId)
    {
        var response = await _client.SendAsync(HttpMethod.Post, $"/api/patients/{patientId}/clinical-records",
            psychologist.AccessToken, body: new { appointmentId, content = "Rascunho fictício de evolução." });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    private static string DateKey(DateTimeOffset value) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(value, SaoPaulo).DateTime).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

    [MySqlFact]
    public async Task Day_lists_the_chosen_day_with_week_counts_and_next_appointment()
    {
        var clinic = await ClinicScenario.CreateAsync(_client);
        var psi1 = clinic.Psychologist.Session.User.Id;
        var psi2 = clinic.OtherPsychologist.Session.User.Id;
        var patient1 = await CreatePatientAsync(_client, clinic.Receptionist, "Paciente Dia Um", [psi1]);
        var patient2 = await CreatePatientAsync(_client, clinic.Receptionist, "Paciente Dia Dois", [psi2]);

        var past = await ScheduleAsync(clinic.Receptionist, patient1.Id, psi1, TodayAt(-5, 10));
        await MarkAsync(clinic.Receptionist, past.Id, "complete");
        await DraftAsync(clinic.Psychologist, patient1.Id, past.Id);

        var next = await ScheduleAsync(clinic.Receptionist, patient1.Id, psi1, TodayAt(1, 10));
        var other = await ScheduleAsync(clinic.Receptionist, patient2.Id, psi2, TodayAt(1, 14));
        await ScheduleAsync(clinic.Receptionist, patient2.Id, psi2, TodayAt(3, 9));
        var tomorrow = "?date=" + DateKey(TodayAt(1, 10));

        // Psicólogo: só as próprias consultas, com o resumo do prontuário (sem conteúdo).
        var psychologist = await DayAsync(clinic.Psychologist, tomorrow);
        var mine = Assert.Single(psychologist.Appointments);
        Assert.Equal(next.Id, mine.Appointment.Id);
        Assert.False(mine.IsFirstSession);
        Assert.Equal(7, psychologist.Week.Count);
        Assert.Equal(psychologist.Date, psychologist.WeekStart);
        Assert.Equal(1, psychologist.Week[0].ActiveAppointments);
        Assert.NotNull(psychologist.Next);
        Assert.Equal(next.Id, psychologist.Next.AppointmentId);
        Assert.Equal(2, psychologist.Next.SessionNumber);
        Assert.NotNull(psychologist.Next.Clinical);
        Assert.Equal(1, psychologist.Next.Clinical.RecordCount);
        Assert.Equal(ClinicalRecordStatus.Draft, psychologist.Next.Clinical.LastRecordStatus);

        // Situação do registro do dia da consulta realizada.
        var pastDay = await DayAsync(clinic.Psychologist, "?date=" + DateKey(TodayAt(-5, 10)));
        Assert.Equal(ClinicalRecordStatus.Draft, Assert.Single(pastDay.Appointments).RecordStatus);
        Assert.Null(pastDay.Next);

        // Recepção: todas as consultas, nunca dados clínicos.
        var receptionist = await DayAsync(clinic.Receptionist, tomorrow);
        Assert.Equal(new[] { next.Id, other.Id }, receptionist.Appointments.Select(a => a.Appointment.Id));
        Assert.All(receptionist.Appointments, a => Assert.Null(a.RecordStatus));
        Assert.Equal(next.Id, receptionist.Next!.AppointmentId);
        Assert.Null(receptionist.Next.Clinical);
        Assert.Equal(2, receptionist.Week[0].ActiveAppointments);
        Assert.Equal(1, receptionist.Week[2].ActiveAppointments);
        var receptionistPast = await DayAsync(clinic.Receptionist, "?date=" + DateKey(TodayAt(-5, 10)));
        Assert.Null(Assert.Single(receptionistPast.Appointments).RecordStatus);

        // Outro psicólogo: só a própria consulta, primeira sessão.
        var otherDay = await DayAsync(clinic.OtherPsychologist, tomorrow);
        var otherAppointment = Assert.Single(otherDay.Appointments);
        Assert.True(otherAppointment.IsFirstSession);
        Assert.Null(otherAppointment.RecordStatus);

        // Faixa da semana começando em outro dia.
        var shifted = await DayAsync(clinic.Receptionist, tomorrow + "&weekStart=" + DateKey(TodayAt(-1, 10)));
        Assert.Equal(2, shifted.Week[2].ActiveAppointments);
    }

    [MySqlFact]
    public async Task Day_rejects_dates_more_than_a_year_away()
    {
        var clinic = await ClinicScenario.CreateAsync(_client);
        var response = await _client.SendAsync(HttpMethod.Get, "/api/dashboard/day?date=" + DateKey(TodayAt(400, 10)), clinic.Receptionist.AccessToken);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
    }

    [MySqlFact]
    public async Task Summary_lists_patients_that_need_attention()
    {
        var clinic = await ClinicScenario.CreateAsync(_client);
        var psi1 = clinic.Psychologist.Session.User.Id;
        var withDraft = await CreatePatientAsync(_client, clinic.Receptionist, "Paciente Rascunho", [psi1]);
        var missed = await CreatePatientAsync(_client, clinic.Receptionist, "Paciente Falta", [psi1]);
        var away = await CreatePatientAsync(_client, clinic.Receptionist, "Paciente Sumido", [psi1]);
        var booked = await CreatePatientAsync(_client, clinic.Receptionist, "Paciente Agendado", [psi1]);

        var draftAppointment = await ScheduleAsync(clinic.Receptionist, withDraft.Id, psi1, TodayAt(-5, 10));
        await MarkAsync(clinic.Receptionist, draftAppointment.Id, "complete");
        await DraftAsync(clinic.Psychologist, withDraft.Id, draftAppointment.Id);

        var noShow = await ScheduleAsync(clinic.Receptionist, missed.Id, psi1, TodayAt(-3, 10));
        await MarkAsync(clinic.Receptionist, noShow.Id, "no-show");

        var old = await ScheduleAsync(clinic.Receptionist, away.Id, psi1, TodayAt(-40, 10));
        await MarkAsync(clinic.Receptionist, old.Id, "complete");

        await ScheduleAsync(clinic.Receptionist, booked.Id, psi1, TodayAt(2, 10));

        var psychologist = await SummaryAsync(clinic.Psychologist);
        Assert.Equal(3, psychologist.PatientsWithoutReturn);
        Assert.Equal(
            new[] { (withDraft.Id, DashboardAttentionReasons.Draft), (missed.Id, DashboardAttentionReasons.NoShow), (away.Id, DashboardAttentionReasons.Inactive) },
            psychologist.Attention!.Select(i => (i.PatientId, i.Reason)));
        Assert.Equal(draftAppointment.Id, psychologist.Attention![0].AppointmentId);

        // Papéis administrativos não veem rascunhos (dado clínico), só faltas e ausência de consultas.
        var receptionist = await SummaryAsync(clinic.Receptionist);
        Assert.Equal(3, receptionist.PatientsWithoutReturn);
        Assert.Equal(
            new[] { (missed.Id, DashboardAttentionReasons.NoShow), (away.Id, DashboardAttentionReasons.Inactive) },
            receptionist.Attention!.Select(i => (i.PatientId, i.Reason)));

        // Quem não vê pacientes não recebe a lista.
        var other = await SummaryAsync(clinic.OtherPsychologist);
        Assert.Empty(other.Attention!);
        Assert.Equal(0, other.PatientsWithoutReturn);
    }

    [MySqlFact]
    public async Task Summary_requires_authentication()
    {
        var response = await _client.GetAsync(new Uri("/api/dashboard/summary", UriKind.Relative), Ct);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }
}
