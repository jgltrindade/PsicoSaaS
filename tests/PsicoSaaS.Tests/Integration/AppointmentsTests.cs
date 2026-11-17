using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PsicoSaaS.Application.Abstractions;
using PsicoSaaS.Application.Appointments;
using PsicoSaaS.Application.Common;
using PsicoSaaS.Domain.Entities;
using PsicoSaaS.Domain.Enums;
using PsicoSaaS.Infrastructure.Persistence;
using PsicoSaaS.Infrastructure.Tenancy;
using PsicoSaaS.Tests.Integration.Infrastructure;
using static PsicoSaaS.Tests.Integration.Infrastructure.ApiTestClient;
using static PsicoSaaS.Tests.Integration.Infrastructure.ClinicScenario;

namespace PsicoSaaS.Tests.Integration;

[Collection(MySqlTestGroup.Name)]
public sealed class AppointmentsTests(PsicoSaaSApiFactory factory)
{
    // Segunda-feira futura fixa, em horário de São Paulo (UTC-3), para os testes de agenda.
    private static readonly DateTimeOffset Monday = new(2030, 1, 7, 9, 0, 0, TimeSpan.FromHours(-3));

    private readonly HttpClient _client = factory.CreateApiClient();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed record Setup(ClinicScenario Clinic, Guid PatientId, Guid OtherPatientId);

    /// <summary>Clínica com um paciente vinculado ao Psicólogo 1 e outro vinculado ao Psicólogo 2.</summary>
    private async Task<Setup> CreateSetupAsync()
    {
        var clinic = await ClinicScenario.CreateAsync(_client);
        var patient = await CreatePatientAsync(_client, clinic.Receptionist, "Paciente Agenda", [clinic.Psychologist.Session.User.Id]);
        var other = await CreatePatientAsync(_client, clinic.Receptionist, "Paciente Outro Psi", [clinic.OtherPsychologist.Session.User.Id]);
        return new Setup(clinic, patient.Id, other.Id);
    }

    private static object Body(Guid patientId, Guid professionalId, DateTimeOffset startsAt, int duration = 50, decimal price = 220.50m) => new
    {
        patientId,
        professionalUserId = professionalId,
        startsAt,
        durationMinutes = duration,
        modality = "InPerson",
        price,
    };

    private async Task<HttpResponseMessage> CreateAsync(TestSession session, object body) =>
        await _client.SendAsync(HttpMethod.Post, "/api/appointments", session.AccessToken, body: body);

    private async Task<AppointmentDto> CreateOkAsync(TestSession session, object body)
    {
        var response = await CreateAsync(session, body);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<AppointmentDto>(Json, Ct))!;
    }

    private async Task<List<AppointmentDto>> ListAsync(TestSession session, DateTimeOffset from, DateTimeOffset to)
    {
        var url = $"/api/appointments?from={Uri.EscapeDataString(from.UtcDateTime.ToString("O"))}&to={Uri.EscapeDataString(to.UtcDateTime.ToString("O"))}";
        var response = await _client.SendAsync(HttpMethod.Get, url, session.AccessToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<List<AppointmentDto>>(Json, Ct))!;
    }

    [MySqlFact]
    public async Task Receptionist_schedules_appointment_and_times_are_stored_in_utc()
    {
        var setup = await CreateSetupAsync();
        var psychologistId = setup.Clinic.Psychologist.Session.User.Id;

        var appointment = await CreateOkAsync(setup.Clinic.Receptionist, Body(setup.PatientId, psychologistId, Monday));

        Assert.Equal(new DateTime(2030, 1, 7, 12, 0, 0, DateTimeKind.Utc), appointment.StartsAtUtc);
        Assert.Equal(DateTimeKind.Utc, appointment.StartsAtUtc.Kind);
        Assert.Equal(appointment.StartsAtUtc.AddMinutes(50), appointment.EndsAtUtc);
        Assert.Equal(AppointmentStatus.Scheduled, appointment.Status);
        Assert.Equal(220.50m, appointment.Price);
        Assert.Equal("Paciente Agenda", appointment.PatientName);
        Assert.Equal("Membro psi1", appointment.ProfessionalName);
        Assert.True(appointment.Permissions.CanEdit);
    }

    [MySqlFact]
    public async Task Overlapping_appointments_of_the_same_professional_are_blocked()
    {
        var setup = await CreateSetupAsync();
        var psychologistId = setup.Clinic.Psychologist.Session.User.Id;
        var secondPatient = await CreatePatientAsync(_client, setup.Clinic.Receptionist, "Segundo Paciente", [psychologistId]);

        await CreateOkAsync(setup.Clinic.Receptionist, Body(setup.PatientId, psychologistId, Monday));

        var overlap = await CreateAsync(setup.Clinic.Receptionist, Body(secondPatient.Id, psychologistId, Monday.AddMinutes(30)));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, overlap.StatusCode);
        Assert.Equal("O psicólogo já possui uma consulta nesse horário.", (await overlap.Content.ReadFromJsonAsync<ProblemDetails>(Ct))?.Detail);

        // Encostado no fim da consulta anterior: permitido.
        await CreateOkAsync(setup.Clinic.Receptionist, Body(secondPatient.Id, psychologistId, Monday.AddMinutes(50)));

        // Outro profissional no mesmo horário: permitido.
        await CreateOkAsync(setup.Clinic.Receptionist, Body(setup.OtherPatientId, setup.Clinic.OtherPsychologist.Session.User.Id, Monday));
    }

    [MySqlFact]
    public async Task Overlap_is_accepted_only_when_explicitly_enabled_on_the_server()
    {
        // Mesma API e mesmo banco, com Scheduling:AllowOverlappingAppointments = true (especificação §4.3).
        await using var allowing = factory.WithWebHostBuilder(b => b.UseSetting("Scheduling:AllowOverlappingAppointments", "true"));
        using var client = allowing.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            HandleCookies = false,
            AllowAutoRedirect = false,
        });

        var clinic = await ClinicScenario.CreateAsync(client);
        var psychologistId = clinic.Psychologist.Session.User.Id;
        var first = await CreatePatientAsync(client, clinic.Receptionist, "Paciente Grupo 1", [psychologistId]);
        var second = await CreatePatientAsync(client, clinic.Receptionist, "Paciente Grupo 2", [psychologistId]);

        async Task<HttpResponseMessage> PostAsync(Guid patientId) =>
            await client.SendAsync(HttpMethod.Post, "/api/appointments", clinic.Receptionist.AccessToken, body: Body(patientId, psychologistId, Monday));

        Assert.Equal(HttpStatusCode.Created, (await PostAsync(first.Id)).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await PostAsync(second.Id)).StatusCode);

        // As outras regras continuam: paciente não vinculado ao psicólogo segue recusado.
        var unassigned = await CreatePatientAsync(client, clinic.Receptionist, "Paciente Sem Vínculo", [clinic.OtherPsychologist.Session.User.Id]);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await PostAsync(unassigned.Id)).StatusCode);

        // A configuração aparece (somente leitura) nas configurações da organização.
        var settings = await client.SendAsync(HttpMethod.Get, "/api/organizations/current/settings", clinic.Receptionist.AccessToken);
        Assert.True((await settings.Content.ReadFromJsonAsync<PsicoSaaS.Application.WhatsApp.OrganizationSettingsDto>(Json, Ct))!.AllowsOverlappingAppointments);
    }

    [MySqlFact]
    public async Task Cancelled_appointment_frees_the_time_slot()
    {
        var setup = await CreateSetupAsync();
        var psychologistId = setup.Clinic.Psychologist.Session.User.Id;
        var first = await CreateOkAsync(setup.Clinic.Receptionist, Body(setup.PatientId, psychologistId, Monday));

        var cancel = await _client.SendAsync(HttpMethod.Post, $"/api/appointments/{first.Id}/cancel", setup.Clinic.Receptionist.AccessToken,
            body: new { reason = "Paciente solicitou remarcação" });
        Assert.Equal(HttpStatusCode.OK, cancel.StatusCode);
        var cancelled = await cancel.Content.ReadFromJsonAsync<AppointmentDto>(Json, Ct);
        Assert.Equal(AppointmentStatus.Cancelled, cancelled!.Status);
        Assert.False(cancelled.Permissions.CanEdit);

        await CreateOkAsync(setup.Clinic.Receptionist, Body(setup.PatientId, psychologistId, Monday));
    }

    [MySqlFact]
    public async Task Concurrent_requests_for_the_same_slot_create_only_one_appointment()
    {
        var setup = await CreateSetupAsync();
        var psychologistId = setup.Clinic.Psychologist.Session.User.Id;
        var slot = Monday.AddDays(1);

        var responses = await Task.WhenAll(Enumerable.Range(0, 6).Select(i =>
            CreateAsync(setup.Clinic.Receptionist, Body(setup.PatientId, psychologistId, slot.AddMinutes(i * 5)))));

        Assert.Equal(1, responses.Count(r => r.StatusCode == HttpStatusCode.Created));
        Assert.Equal(5, responses.Count(r => r.StatusCode == HttpStatusCode.UnprocessableEntity));
        Assert.Single(await ListAsync(setup.Clinic.Owner, slot.AddHours(-1), slot.AddHours(2)));
    }

    [MySqlFact]
    public async Task Appointment_requires_active_patient_assigned_to_a_psychologist_of_the_organization()
    {
        var setup = await CreateSetupAsync();
        var otherOrganization = await RegisterAsync(_client);
        var receptionist = setup.Clinic.Receptionist;

        // Psicólogo não vinculado ao paciente.
        var notAssigned = await CreateAsync(receptionist, Body(setup.PatientId, setup.Clinic.OtherPsychologist.Session.User.Id, Monday));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, notAssigned.StatusCode);

        // Profissional sem papel de psicólogo ou de outra organização.
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await CreateAsync(receptionist, Body(setup.PatientId, receptionist.Session.User.Id, Monday))).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await CreateAsync(receptionist, Body(setup.PatientId, otherOrganization.Session.User.Id, Monday))).StatusCode);

        // Paciente de outra organização.
        var foreignPatient = await CreatePatientAsync(_client, otherOrganization, "Paciente Externo");
        Assert.Equal(HttpStatusCode.UnprocessableEntity,
            (await CreateAsync(receptionist, Body(foreignPatient.Id, setup.Clinic.Psychologist.Session.User.Id, Monday))).StatusCode);

        // Paciente inativo.
        await _client.SendAsync(HttpMethod.Put, $"/api/patients/{setup.PatientId}", receptionist.AccessToken,
            body: new { fullName = "Paciente Agenda", phone = "11987654321", status = "Inactive" });
        var inactive = await CreateAsync(receptionist, Body(setup.PatientId, setup.Clinic.Psychologist.Session.User.Id, Monday));
        Assert.Equal("Pacientes inativos não podem ser agendados.", (await inactive.Content.ReadFromJsonAsync<ProblemDetails>(Ct))?.Detail);
    }

    [MySqlFact]
    public async Task Psychologist_manages_and_sees_only_own_appointments()
    {
        var setup = await CreateSetupAsync();
        var psychologist = setup.Clinic.Psychologist;
        var other = setup.Clinic.OtherPsychologist;

        var own = await CreateOkAsync(psychologist, Body(setup.PatientId, psychologist.Session.User.Id, Monday));
        var others = await CreateOkAsync(setup.Clinic.Receptionist, Body(setup.OtherPatientId, other.Session.User.Id, Monday));

        // Não agenda para outro profissional.
        Assert.Equal(HttpStatusCode.Forbidden, (await CreateAsync(psychologist, Body(setup.OtherPatientId, other.Session.User.Id, Monday.AddHours(2)))).StatusCode);

        var list = await ListAsync(psychologist, Monday.AddHours(-1), Monday.AddHours(3));
        Assert.Equal(own.Id, Assert.Single(list).Id);

        Assert.Equal(HttpStatusCode.NotFound, (await _client.SendAsync(HttpMethod.Get, $"/api/appointments/{others.Id}", psychologist.AccessToken)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _client.SendAsync(HttpMethod.Post, $"/api/appointments/{others.Id}/confirm", psychologist.AccessToken)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await _client.SendAsync(HttpMethod.Post, $"/api/appointments/{own.Id}/confirm", psychologist.AccessToken)).StatusCode);
    }

    [MySqlFact]
    public async Task Financial_sees_full_schedule_but_cannot_change_it()
    {
        var setup = await CreateSetupAsync();
        var appointment = await CreateOkAsync(setup.Clinic.Receptionist, Body(setup.PatientId, setup.Clinic.Psychologist.Session.User.Id, Monday));
        await CreateOkAsync(setup.Clinic.Receptionist, Body(setup.OtherPatientId, setup.Clinic.OtherPsychologist.Session.User.Id, Monday));

        var list = await ListAsync(setup.Clinic.Financial, Monday.AddHours(-1), Monday.AddHours(3));
        Assert.Equal(2, list.Count);
        Assert.All(list, a => Assert.False(a.Permissions.CanEdit));

        Assert.Equal(HttpStatusCode.Forbidden, (await CreateAsync(setup.Clinic.Financial, Body(setup.PatientId, setup.Clinic.Psychologist.Session.User.Id, Monday.AddHours(3)))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await _client.SendAsync(HttpMethod.Post, $"/api/appointments/{appointment.Id}/cancel", setup.Clinic.Financial.AccessToken,
            body: new { reason = "Tentativa indevida" })).StatusCode);
    }

    [MySqlFact]
    public async Task Status_flow_enforces_valid_transitions()
    {
        var setup = await CreateSetupAsync();
        var psychologistId = setup.Clinic.Psychologist.Session.User.Id;
        var receptionist = setup.Clinic.Receptionist;

        var future = await CreateOkAsync(receptionist, Body(setup.PatientId, psychologistId, Monday));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await _client.SendAsync(HttpMethod.Post, $"/api/appointments/{future.Id}/complete", receptionist.AccessToken)).StatusCode);

        var noReason = await _client.SendAsync(HttpMethod.Post, $"/api/appointments/{future.Id}/cancel", receptionist.AccessToken, body: new { reason = "" });
        Assert.Equal(HttpStatusCode.BadRequest, noReason.StatusCode);

        // Consulta retroativa (registro de atendimento já realizado).
        var past = await CreateOkAsync(receptionist, Body(setup.PatientId, psychologistId, DateTimeOffset.UtcNow.AddDays(-2)));
        var completed = await _client.SendAsync(HttpMethod.Post, $"/api/appointments/{past.Id}/complete", receptionist.AccessToken);
        Assert.Equal(AppointmentStatus.Completed, (await completed.Content.ReadFromJsonAsync<AppointmentDto>(Json, Ct))!.Status);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await _client.SendAsync(HttpMethod.Post, $"/api/appointments/{past.Id}/cancel", receptionist.AccessToken,
            body: new { reason = "Depois de concluída" })).StatusCode);

        var missed = await CreateOkAsync(receptionist, Body(setup.PatientId, psychologistId, DateTimeOffset.UtcNow.AddDays(-3)));
        var noShow = await _client.SendAsync(HttpMethod.Post, $"/api/appointments/{missed.Id}/no-show", receptionist.AccessToken);
        Assert.Equal(AppointmentStatus.NoShow, (await noShow.Content.ReadFromJsonAsync<AppointmentDto>(Json, Ct))!.Status);
    }

    [MySqlFact]
    public async Task Reschedule_moves_appointment_and_rechecks_overlap()
    {
        var setup = await CreateSetupAsync();
        var psychologistId = setup.Clinic.Psychologist.Session.User.Id;
        var receptionist = setup.Clinic.Receptionist;
        var first = await CreateOkAsync(receptionist, Body(setup.PatientId, psychologistId, Monday));
        var second = await CreateOkAsync(receptionist, Body(setup.PatientId, psychologistId, Monday.AddHours(2)));

        object Update(DateTimeOffset startsAt, int duration = 50) => new
        {
            professionalUserId = psychologistId,
            startsAt,
            durationMinutes = duration,
            modality = "Online",
            price = 300m,
        };

        // Estender a própria consulta não conflita com ela mesma.
        var extended = await _client.SendAsync(HttpMethod.Put, $"/api/appointments/{first.Id}", receptionist.AccessToken, body: Update(Monday, 90));
        Assert.Equal(HttpStatusCode.OK, extended.StatusCode);
        var dto = await extended.Content.ReadFromJsonAsync<AppointmentDto>(Json, Ct);
        Assert.Equal(AppointmentModality.Online, dto!.Modality);
        Assert.Equal(300m, dto.Price);

        var conflict = await _client.SendAsync(HttpMethod.Put, $"/api/appointments/{second.Id}", receptionist.AccessToken, body: Update(Monday.AddMinutes(60)));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, conflict.StatusCode);
    }

    [MySqlFact]
    public async Task Range_query_is_validated_and_returns_only_overlapping_appointments()
    {
        var setup = await CreateSetupAsync();
        var psychologistId = setup.Clinic.Psychologist.Session.User.Id;
        await CreateOkAsync(setup.Clinic.Receptionist, Body(setup.PatientId, psychologistId, Monday));
        await CreateOkAsync(setup.Clinic.Receptionist, Body(setup.PatientId, psychologistId, Monday.AddDays(2)));

        Assert.Single(await ListAsync(setup.Clinic.Owner, Monday.AddMinutes(30), Monday.AddDays(1)));
        Assert.Equal(2, (await ListAsync(setup.Clinic.Owner, Monday.AddDays(-1), Monday.AddDays(6))).Count);

        var tooLong = await _client.SendAsync(HttpMethod.Get,
            $"/api/appointments?from=2030-01-01T00:00:00Z&to=2030-04-01T00:00:00Z", setup.Clinic.Owner.AccessToken);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, tooLong.StatusCode);

        var missing = await _client.SendAsync(HttpMethod.Get, "/api/appointments", setup.Clinic.Owner.AccessToken);
        Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);
    }

    [MySqlFact]
    public async Task Patient_history_is_ordered_and_scoped()
    {
        var setup = await CreateSetupAsync();
        var psychologistId = setup.Clinic.Psychologist.Session.User.Id;
        var older = await CreateOkAsync(setup.Clinic.Receptionist, Body(setup.PatientId, psychologistId, Monday));
        var newer = await CreateOkAsync(setup.Clinic.Receptionist, Body(setup.PatientId, psychologistId, Monday.AddDays(7)));

        var response = await _client.SendAsync(HttpMethod.Get, $"/api/patients/{setup.PatientId}/appointments", setup.Clinic.Receptionist.AccessToken);
        var history = await response.Content.ReadFromJsonAsync<PagedResult<AppointmentDto>>(Json, Ct);
        Assert.Equal([newer.Id, older.Id], history!.Items.Select(a => a.Id));

        // Psicólogo sem vínculo com o paciente não vê o histórico.
        Assert.Equal(HttpStatusCode.NotFound, (await _client.SendAsync(HttpMethod.Get, $"/api/patients/{setup.PatientId}/appointments",
            setup.Clinic.OtherPsychologist.AccessToken)).StatusCode);
    }

    [MySqlFact]
    public async Task Other_tenant_cannot_see_or_change_appointments()
    {
        var setup = await CreateSetupAsync();
        var otherOrganization = await RegisterAsync(_client);
        var appointment = await CreateOkAsync(setup.Clinic.Receptionist, Body(setup.PatientId, setup.Clinic.Psychologist.Session.User.Id, Monday));

        Assert.Empty(await ListAsync(otherOrganization, Monday.AddHours(-1), Monday.AddHours(2)));
        Assert.Equal(HttpStatusCode.NotFound, (await _client.SendAsync(HttpMethod.Get, $"/api/appointments/{appointment.Id}", otherOrganization.AccessToken)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _client.SendAsync(HttpMethod.Post, $"/api/appointments/{appointment.Id}/cancel", otherOrganization.AccessToken,
            body: new { reason = "Invasão" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _client.SendAsync(HttpMethod.Get, $"/api/patients/{setup.PatientId}/appointments", otherOrganization.AccessToken)).StatusCode);
    }

    [MySqlFact]
    public async Task Database_rejects_appointment_with_patient_of_another_organization()
    {
        var setup = await CreateSetupAsync();
        var otherOrganization = await RegisterAsync(_client);
        var foreignPatient = await CreatePatientAsync(_client, otherOrganization, "Paciente Externo");

        await using var scope = factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().Set(
            new TenantInfo(setup.Clinic.OrganizationId, setup.Clinic.Owner.Session.User.Id, Guid.NewGuid(), new HashSet<OrganizationRole>()));
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        db.Appointments.Add(new Appointment(setup.Clinic.OrganizationId, foreignPatient.Id, setup.Clinic.Owner.Session.User.Id,
            new AppointmentSchedule(setup.Clinic.Psychologist.Session.User.Id, Monday.UtcDateTime, 50, AppointmentModality.InPerson, 100m, null), DateTime.UtcNow));

        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync(Ct));
    }
}
