using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PsicoSaaS.Application.Abstractions;
using PsicoSaaS.Application.Common;
using PsicoSaaS.Application.Patients;
using PsicoSaaS.Domain.Entities;
using PsicoSaaS.Domain.Enums;
using PsicoSaaS.Infrastructure.Persistence;
using PsicoSaaS.Infrastructure.Tenancy;
using PsicoSaaS.Tests.Integration.Infrastructure;
using static PsicoSaaS.Tests.Integration.Infrastructure.ApiTestClient;
using static PsicoSaaS.Tests.Integration.Infrastructure.ClinicScenario;

namespace PsicoSaaS.Tests.Integration;

[Collection(MySqlTestGroup.Name)]
public sealed class PatientsTests(PsicoSaaSApiFactory factory)
{
    private readonly HttpClient _client = factory.CreateApiClient();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [MySqlFact]
    public async Task Receptionist_creates_patient_with_normalized_data_and_assigned_psychologist()
    {
        var clinic = await ClinicScenario.CreateAsync(_client);

        var response = await _client.SendAsync(HttpMethod.Post, "/api/patients", clinic.Receptionist.AccessToken, body: new
        {
            fullName = "  Helena Duarte  ",
            birthDate = "1990-04-12",
            phone = "+55 (11) 98765-4321",
            email = "helena@exemplo.test",
            cpf = "529.982.247-25",
            emergencyContactName = "Contato Fictício",
            emergencyContactPhone = "(11) 3333-4444",
            administrativeNotes = "Prefere horários pela manhã.",
            professionalUserIds = new[] { clinic.Psychologist.Session.User.Id },
        });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var patient = await response.Content.ReadFromJsonAsync<PatientDetailDto>(Json, Ct);
        Assert.NotNull(patient);
        Assert.Equal("Helena Duarte", patient.FullName);
        Assert.Equal("11987654321", patient.Phone);
        Assert.Equal("52998224725", patient.Cpf);
        Assert.Equal("1133334444", patient.EmergencyContactPhone);
        Assert.Equal(new DateOnly(1990, 4, 12), patient.BirthDate);
        Assert.Equal(PatientStatus.Active, patient.Status);
        Assert.Equal(clinic.Psychologist.Session.User.Id, Assert.Single(patient.Professionals).UserId);
        Assert.True(patient.Permissions.CanEdit);
        Assert.True(patient.Permissions.CanManageAssignments);
        Assert.Equal($"/api/patients/{patient.Id}", response.Headers.Location?.AbsolutePath);
    }

    [MySqlFact]
    public async Task Invalid_patient_data_returns_field_errors()
    {
        var clinic = await ClinicScenario.CreateAsync(_client);

        var response = await _client.SendAsync(HttpMethod.Post, "/api/patients", clinic.Receptionist.AccessToken, body: new
        {
            fullName = "",
            phone = "1234",
            cpf = "111.111.111-11",
            birthDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(2)).ToString("yyyy-MM-dd"),
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ValidationProblemDetails>(Ct);
        Assert.NotNull(problem);
        Assert.Contains("Informe um telefone válido com DDD.", problem.Errors["Phone"]);
        Assert.Contains("Informe um CPF válido.", problem.Errors["Cpf"]);
        Assert.Contains("Informe uma data de nascimento válida.", problem.Errors["BirthDate"]);
        Assert.True(problem.Errors.ContainsKey("FullName"));
    }

    [MySqlFact]
    public async Task Cpf_is_unique_per_organization_but_not_across_organizations()
    {
        var clinic = await ClinicScenario.CreateAsync(_client);
        var otherOrganization = await RegisterAsync(_client);
        var body = new { fullName = "Paciente CPF", phone = "11987654321", cpf = "111.444.777-35" };

        Assert.Equal(HttpStatusCode.Created, (await _client.SendAsync(HttpMethod.Post, "/api/patients", clinic.Receptionist.AccessToken, body: body)).StatusCode);

        var duplicate = await _client.SendAsync(HttpMethod.Post, "/api/patients", clinic.Owner.AccessToken, body: body);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, duplicate.StatusCode);
        var problem = await duplicate.Content.ReadFromJsonAsync<ProblemDetails>(Ct);
        Assert.Equal("Já existe um paciente com este CPF nesta organização.", problem?.Detail);

        var otherTenant = await _client.SendAsync(HttpMethod.Post, "/api/patients", otherOrganization.AccessToken, body: body);
        Assert.Equal(HttpStatusCode.Created, otherTenant.StatusCode);
    }

    [MySqlFact]
    public async Task Search_and_pagination_work_by_name_and_phone()
    {
        var clinic = await ClinicScenario.CreateAsync(_client);
        foreach (var name in new[] { "Ana Clara Souza", "Bruno Teixeira", "Carla Souza Lima" })
        {
            await CreatePatientAsync(_client, clinic.Receptionist, name);
        }

        var byName = await ListAsync(clinic.Receptionist, "?search=souza");
        Assert.Equal(2, byName.TotalCount);
        Assert.Equal(["Ana Clara Souza", "Carla Souza Lima"], byName.Items.Select(i => i.FullName));

        var byPhone = await ListAsync(clinic.Receptionist, "?search=98765-43");
        Assert.Equal(3, byPhone.TotalCount);

        var page2 = await ListAsync(clinic.Receptionist, "?page=2&pageSize=2");
        Assert.Equal(3, page2.TotalCount);
        Assert.Equal("Carla Souza Lima", Assert.Single(page2.Items).FullName);

        var capped = await ListAsync(clinic.Receptionist, "?pageSize=5000");
        Assert.Equal(Paging.MaxPageSize, capped.PageSize);
    }

    [MySqlFact]
    public async Task Psychologist_sees_and_edits_only_assigned_patients()
    {
        var clinic = await ClinicScenario.CreateAsync(_client);
        var mine = await CreatePatientAsync(_client, clinic.Receptionist, "Paciente do Psi 1", [clinic.Psychologist.Session.User.Id]);
        var others = await CreatePatientAsync(_client, clinic.Receptionist, "Paciente do Psi 2", [clinic.OtherPsychologist.Session.User.Id]);

        var list = await ListAsync(clinic.Psychologist, string.Empty);
        Assert.Equal(mine.Id, Assert.Single(list.Items).Id);

        Assert.Equal(HttpStatusCode.OK, (await _client.SendAsync(HttpMethod.Get, $"/api/patients/{mine.Id}", clinic.Psychologist.AccessToken)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _client.SendAsync(HttpMethod.Get, $"/api/patients/{others.Id}", clinic.Psychologist.AccessToken)).StatusCode);

        var updateOwn = await _client.SendAsync(HttpMethod.Put, $"/api/patients/{mine.Id}", clinic.Psychologist.AccessToken, body: UpdateBody("Nome Atualizado"));
        Assert.Equal(HttpStatusCode.OK, updateOwn.StatusCode);

        var updateOthers = await _client.SendAsync(HttpMethod.Put, $"/api/patients/{others.Id}", clinic.Psychologist.AccessToken, body: UpdateBody("Tentativa"));
        Assert.Equal(HttpStatusCode.NotFound, updateOthers.StatusCode);
    }

    [MySqlFact]
    public async Task Psychologist_creating_patient_is_assigned_automatically_and_cannot_assign_others()
    {
        var clinic = await ClinicScenario.CreateAsync(_client);

        var patient = await CreatePatientAsync(_client, clinic.Psychologist, "Paciente Novo");
        Assert.Equal(clinic.Psychologist.Session.User.Id, Assert.Single(patient.Professionals).UserId);
        Assert.False(patient.Permissions.CanManageAssignments);

        var forOthers = await _client.SendAsync(HttpMethod.Post, "/api/patients", clinic.Psychologist.AccessToken, body: new
        {
            fullName = "Paciente de Outro",
            phone = "11987654321",
            professionalUserIds = new[] { clinic.OtherPsychologist.Session.User.Id },
        });
        Assert.Equal(HttpStatusCode.Forbidden, forOthers.StatusCode);

        var assign = await _client.SendAsync(HttpMethod.Post, $"/api/patients/{patient.Id}/assignments", clinic.Psychologist.AccessToken,
            body: new { professionalUserId = clinic.OtherPsychologist.Session.User.Id });
        Assert.Equal(HttpStatusCode.Forbidden, assign.StatusCode);
    }

    [MySqlFact]
    public async Task Financial_reads_patients_but_cannot_create_edit_or_assign()
    {
        var clinic = await ClinicScenario.CreateAsync(_client);
        var patient = await CreatePatientAsync(_client, clinic.Receptionist, "Paciente Financeiro");

        Assert.Equal(1, (await ListAsync(clinic.Financial, string.Empty)).TotalCount);
        var detail = await _client.SendAsync(HttpMethod.Get, $"/api/patients/{patient.Id}", clinic.Financial.AccessToken);
        var dto = await detail.Content.ReadFromJsonAsync<PatientDetailDto>(Json, Ct);
        Assert.False(dto!.Permissions.CanEdit);

        var create = await _client.SendAsync(HttpMethod.Post, "/api/patients", clinic.Financial.AccessToken, body: new { fullName = "X Y Z", phone = "11987654321" });
        Assert.Equal(HttpStatusCode.Forbidden, create.StatusCode);
        var problem = await create.Content.ReadFromJsonAsync<ProblemDetails>(Ct);
        Assert.Equal("Acesso negado", problem?.Title);

        Assert.Equal(HttpStatusCode.Forbidden, (await _client.SendAsync(HttpMethod.Put, $"/api/patients/{patient.Id}", clinic.Financial.AccessToken, body: UpdateBody("X"))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await _client.SendAsync(HttpMethod.Post, $"/api/patients/{patient.Id}/assignments", clinic.Financial.AccessToken,
            body: new { professionalUserId = clinic.Psychologist.Session.User.Id })).StatusCode);
    }

    [MySqlFact]
    public async Task Assignments_can_be_ended_and_reactivated_and_drive_psychologist_access()
    {
        var clinic = await ClinicScenario.CreateAsync(_client);
        var patient = await CreatePatientAsync(_client, clinic.Receptionist, "Paciente Vínculo");
        var psychologistId = clinic.Psychologist.Session.User.Id;

        Assert.Equal(HttpStatusCode.NotFound, (await _client.SendAsync(HttpMethod.Get, $"/api/patients/{patient.Id}", clinic.Psychologist.AccessToken)).StatusCode);

        var assign = await _client.SendAsync(HttpMethod.Post, $"/api/patients/{patient.Id}/assignments", clinic.Receptionist.AccessToken, body: new { professionalUserId = psychologistId });
        Assert.Equal(HttpStatusCode.OK, assign.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await _client.SendAsync(HttpMethod.Get, $"/api/patients/{patient.Id}", clinic.Psychologist.AccessToken)).StatusCode);

        var end = await _client.SendAsync(HttpMethod.Delete, $"/api/patients/{patient.Id}/assignments/{psychologistId}", clinic.Receptionist.AccessToken);
        var ended = await end.Content.ReadFromJsonAsync<PatientDetailDto>(Json, Ct);
        Assert.Empty(ended!.Professionals);
        Assert.Equal(HttpStatusCode.NotFound, (await _client.SendAsync(HttpMethod.Get, $"/api/patients/{patient.Id}", clinic.Psychologist.AccessToken)).StatusCode);

        // Reativação reaproveita o vínculo (índice único por paciente/profissional).
        var reassign = await _client.SendAsync(HttpMethod.Post, $"/api/patients/{patient.Id}/assignments", clinic.Receptionist.AccessToken, body: new { professionalUserId = psychologistId });
        Assert.Equal(HttpStatusCode.OK, reassign.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await _client.SendAsync(HttpMethod.Get, $"/api/patients/{patient.Id}", clinic.Psychologist.AccessToken)).StatusCode);
    }

    [MySqlFact]
    public async Task Patient_cannot_be_assigned_to_non_psychologist_or_professional_of_another_organization()
    {
        var clinic = await ClinicScenario.CreateAsync(_client);
        var otherOrganization = await RegisterAsync(_client);
        var patient = await CreatePatientAsync(_client, clinic.Receptionist);

        var toReceptionist = await _client.SendAsync(HttpMethod.Post, $"/api/patients/{patient.Id}/assignments", clinic.Owner.AccessToken,
            body: new { professionalUserId = clinic.Receptionist.Session.User.Id });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, toReceptionist.StatusCode);

        var toOtherTenant = await _client.SendAsync(HttpMethod.Post, $"/api/patients/{patient.Id}/assignments", clinic.Owner.AccessToken,
            body: new { professionalUserId = otherOrganization.Session.User.Id });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, toOtherTenant.StatusCode);
    }

    [MySqlFact]
    public async Task Database_rejects_assignment_referencing_professional_of_another_organization()
    {
        var clinic = await ClinicScenario.CreateAsync(_client);
        var otherOrganization = await RegisterAsync(_client);
        var patient = await CreatePatientAsync(_client, clinic.Receptionist);

        // Mesmo contornando o serviço, a FK composta (OrganizationId, ProfessionalUserId) barra a gravação.
        await using var scope = factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().Set(
            new TenantInfo(clinic.OrganizationId, clinic.Owner.Session.User.Id, Guid.NewGuid(), new HashSet<OrganizationRole>()));
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        db.PatientProfessionalAssignments.Add(new PatientProfessionalAssignment(clinic.OrganizationId, patient.Id, otherOrganization.Session.User.Id, DateTime.UtcNow));

        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync(Ct));
    }

    [MySqlFact]
    public async Task Other_tenant_cannot_list_read_update_or_assign_patients()
    {
        var clinic = await ClinicScenario.CreateAsync(_client);
        var otherOrganization = await RegisterAsync(_client);
        var patient = await CreatePatientAsync(_client, clinic.Receptionist, "Paciente Isolado");

        var list = await ListAsync(otherOrganization, string.Empty);
        Assert.DoesNotContain(list.Items, p => p.Id == patient.Id);

        Assert.Equal(HttpStatusCode.NotFound, (await _client.SendAsync(HttpMethod.Get, $"/api/patients/{patient.Id}", otherOrganization.AccessToken)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _client.SendAsync(HttpMethod.Put, $"/api/patients/{patient.Id}", otherOrganization.AccessToken, body: UpdateBody("Invasor"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _client.SendAsync(HttpMethod.Post, $"/api/patients/{patient.Id}/assignments", otherOrganization.AccessToken,
            body: new { professionalUserId = otherOrganization.Session.User.Id })).StatusCode);

        var unchanged = await _client.SendAsync(HttpMethod.Get, $"/api/patients/{patient.Id}", clinic.Receptionist.AccessToken);
        Assert.Equal("Paciente Isolado", (await unchanged.Content.ReadFromJsonAsync<PatientDetailDto>(Json, Ct))!.FullName);
    }

    [MySqlFact]
    public async Task Patient_status_can_be_set_to_inactive_and_filtered()
    {
        var clinic = await ClinicScenario.CreateAsync(_client);
        var patient = await CreatePatientAsync(_client, clinic.Receptionist, "Paciente Inativo");
        await CreatePatientAsync(_client, clinic.Receptionist, "Paciente Ativo");

        var update = await _client.SendAsync(HttpMethod.Put, $"/api/patients/{patient.Id}", clinic.Receptionist.AccessToken, body: UpdateBody("Paciente Inativo", "Inactive"));
        Assert.Equal(HttpStatusCode.OK, update.StatusCode);

        var inactive = await ListAsync(clinic.Receptionist, "?status=Inactive");
        Assert.Equal(patient.Id, Assert.Single(inactive.Items).Id);
    }

    private async Task<PagedResult<PatientListItemDto>> ListAsync(TestSession session, string query)
    {
        var response = await _client.SendAsync(HttpMethod.Get, $"/api/patients{query}", session.AccessToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var result = await response.Content.ReadFromJsonAsync<PagedResult<PatientListItemDto>>(Json, Ct);
        Assert.NotNull(result);
        return result;
    }

    private static object UpdateBody(string name, string status = "Active") =>
        new { fullName = name, phone = "11987654321", status };
}
