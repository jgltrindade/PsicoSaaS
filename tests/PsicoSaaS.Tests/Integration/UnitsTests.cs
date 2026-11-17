using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc;
using PsicoSaaS.Application.Appointments;
using PsicoSaaS.Application.Organizations;
using PsicoSaaS.Tests.Integration.Infrastructure;
using static PsicoSaaS.Tests.Integration.Infrastructure.ApiTestClient;
using static PsicoSaaS.Tests.Integration.Infrastructure.ClinicScenario;

namespace PsicoSaaS.Tests.Integration;

[Collection(MySqlTestGroup.Name)]
public sealed class UnitsTests(PsicoSaaSApiFactory factory)
{
    private static readonly DateTimeOffset Tuesday = new(2030, 2, 5, 10, 0, 0, TimeSpan.FromHours(-3));

    private readonly HttpClient _client = factory.CreateApiClient();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private async Task<OrganizationUnitDto> CreateUnitAsync(TestSession session, string name, string? address = "Rua Fictícia, 100")
    {
        var response = await _client.SendAsync(HttpMethod.Post, "/api/units", session.AccessToken, body: new { name, address });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<OrganizationUnitDto>(Json, Ct))!;
    }

    private async Task<List<OrganizationUnitDto>> ListAsync(TestSession session, bool includeInactive = false)
    {
        var response = await _client.SendAsync(HttpMethod.Get, $"/api/units?includeInactive={includeInactive}", session.AccessToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<List<OrganizationUnitDto>>(Json, Ct))!;
    }

    private static object AppointmentBody(Guid patientId, Guid professionalId, Guid? unitId, DateTimeOffset startsAt) => new
    {
        patientId,
        professionalUserId = professionalId,
        startsAt,
        durationMinutes = 50,
        modality = "InPerson",
        price = 200m,
        unitId,
    };

    [MySqlFact]
    public async Task Admin_manages_units_and_other_roles_only_read_active_ones()
    {
        var clinic = await ClinicScenario.CreateAsync(_client);

        var centro = await CreateUnitAsync(clinic.ClinicAdmin, "  Unidade Centro ");
        await CreateUnitAsync(clinic.Owner, "Unidade Norte", address: null);
        Assert.Equal("Unidade Centro", centro.Name);
        Assert.True(centro.IsActive);

        var duplicated = await _client.SendAsync(HttpMethod.Post, "/api/units", clinic.Owner.AccessToken, body: new { name = "Unidade Centro" });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, duplicated.StatusCode);

        foreach (var forbidden in new[] { clinic.Receptionist, clinic.Psychologist, clinic.Financial })
        {
            var response = await _client.SendAsync(HttpMethod.Post, "/api/units", forbidden.AccessToken, body: new { name = "Indevida" });
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        }

        var deactivated = await _client.SendAsync(HttpMethod.Put, $"/api/units/{centro.Id}", clinic.Owner.AccessToken,
            body: new { name = "Unidade Centro", address = "Rua Fictícia, 100", isActive = false });
        Assert.Equal(HttpStatusCode.OK, deactivated.StatusCode);

        var visible = await ListAsync(clinic.Receptionist);
        Assert.Equal(["Unidade Norte"], visible.Select(u => u.Name));
        Assert.Equal(2, (await ListAsync(clinic.Owner, includeInactive: true)).Count);
    }

    [MySqlFact]
    public async Task Units_are_isolated_between_organizations()
    {
        var clinicA = await ClinicScenario.CreateAsync(_client);
        var clinicB = await ClinicScenario.CreateAsync(_client);
        var unitA = await CreateUnitAsync(clinicA.Owner, "Unidade A");

        Assert.Empty(await ListAsync(clinicB.Owner, includeInactive: true));

        var update = await _client.SendAsync(HttpMethod.Put, $"/api/units/{unitA.Id}", clinicB.Owner.AccessToken,
            body: new { name = "Invadida", isActive = true });
        Assert.Equal(HttpStatusCode.NotFound, update.StatusCode);

        // Consulta da clínica B não pode apontar para a unidade da clínica A.
        var patientB = await CreatePatientAsync(_client, clinicB.Receptionist, "Paciente B", [clinicB.Psychologist.Session.User.Id]);
        var appointment = await _client.SendAsync(HttpMethod.Post, "/api/appointments", clinicB.Receptionist.AccessToken,
            body: AppointmentBody(patientB.Id, clinicB.Psychologist.Session.User.Id, unitA.Id, Tuesday));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, appointment.StatusCode);
        var problem = await appointment.Content.ReadFromJsonAsync<ProblemDetails>(Json, Ct);
        Assert.Equal("appointment.unit-invalid", problem!.Extensions["code"]?.ToString());
    }

    [MySqlFact]
    public async Task Appointment_keeps_its_unit_even_after_the_unit_is_deactivated()
    {
        var clinic = await ClinicScenario.CreateAsync(_client);
        var psychologistId = clinic.Psychologist.Session.User.Id;
        var patient = await CreatePatientAsync(_client, clinic.Receptionist, "Paciente Unidade", [psychologistId]);
        var unit = await CreateUnitAsync(clinic.Owner, "Unidade Sul");

        var created = await _client.SendAsync(HttpMethod.Post, "/api/appointments", clinic.Receptionist.AccessToken,
            body: AppointmentBody(patient.Id, psychologistId, unit.Id, Tuesday));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var appointment = (await created.Content.ReadFromJsonAsync<AppointmentDto>(Json, Ct))!;
        Assert.Equal(unit.Id, appointment.UnitId);
        Assert.Equal("Unidade Sul", appointment.UnitName);

        await _client.SendAsync(HttpMethod.Put, $"/api/units/{unit.Id}", clinic.Owner.AccessToken,
            body: new { name = "Unidade Sul", isActive = false });

        // Remarcar mantendo a unidade (agora inativa) é permitido…
        var moved = await _client.SendAsync(HttpMethod.Put, $"/api/appointments/{appointment.Id}", clinic.Receptionist.AccessToken,
            body: AppointmentBody(patient.Id, psychologistId, unit.Id, Tuesday.AddHours(2)));
        Assert.Equal(HttpStatusCode.OK, moved.StatusCode);
        Assert.Equal("Unidade Sul", (await moved.Content.ReadFromJsonAsync<AppointmentDto>(Json, Ct))!.UnitName);

        // …mas uma nova consulta não pode usá-la.
        var blocked = await _client.SendAsync(HttpMethod.Post, "/api/appointments", clinic.Receptionist.AccessToken,
            body: AppointmentBody(patient.Id, psychologistId, unit.Id, Tuesday.AddDays(1)));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, blocked.StatusCode);
    }
}
