using System.Net;
using System.Net.Http.Json;
using PsicoSaaS.Application.Appointments;
using PsicoSaaS.Application.Dashboard;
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

    [MySqlFact]
    public async Task Summary_requires_authentication()
    {
        var response = await _client.GetAsync(new Uri("/api/dashboard/summary", UriKind.Relative), Ct);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }
}
