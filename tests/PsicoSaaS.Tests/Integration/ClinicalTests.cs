using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PsicoSaaS.Application.Appointments;
using PsicoSaaS.Application.Clinical;
using PsicoSaaS.Domain.Entities;
using PsicoSaaS.Infrastructure.Persistence;
using PsicoSaaS.Tests.Integration.Infrastructure;
using static PsicoSaaS.Tests.Integration.Infrastructure.ApiTestClient;
using static PsicoSaaS.Tests.Integration.Infrastructure.ClinicScenario;

namespace PsicoSaaS.Tests.Integration;

[Collection(MySqlTestGroup.Name)]
public sealed class ClinicalTests(PsicoSaaSApiFactory factory)
{
    private const string ClinicalText = "Paciente fictício relata ansiedade antes de provas; combinada técnica de respiração.";
    private const string AudioMarker = "MARCADOR-DE-AUDIO-FICTICIO";
    private static readonly DateTimeOffset Session = new(2030, 2, 4, 10, 0, 0, TimeSpan.FromHours(-3));

    private readonly HttpClient _client = factory.CreateApiClient();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed record Setup(ClinicScenario Clinic, Guid PatientId, AppointmentDto Appointment);

    /// <summary>Paciente vinculado aos dois psicólogos; consulta do Psicólogo 1.</summary>
    private async Task<Setup> CreateSetupAsync()
    {
        var clinic = await ClinicScenario.CreateAsync(_client);
        var patient = await CreatePatientAsync(_client, clinic.Receptionist, "Paciente Clínico",
            [clinic.Psychologist.Session.User.Id, clinic.OtherPsychologist.Session.User.Id]);

        var response = await _client.SendAsync(HttpMethod.Post, "/api/appointments", clinic.Receptionist.AccessToken, body: new
        {
            patientId = patient.Id,
            professionalUserId = clinic.Psychologist.Session.User.Id,
            startsAt = Session,
            durationMinutes = 50,
            modality = "InPerson",
            price = 200m,
        });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var appointment = (await response.Content.ReadFromJsonAsync<AppointmentDto>(Json, Ct))!;
        Assert.True(appointment.Permissions.CanAccessClinical is false);
        return new Setup(clinic, patient.Id, appointment);
    }

    private async Task<ClinicalRecordDto> CreateRecordAsync(Setup setup, string content = ClinicalText)
    {
        var response = await _client.SendAsync(HttpMethod.Post, $"/api/patients/{setup.PatientId}/clinical-records",
            setup.Clinic.Psychologist.AccessToken, body: new { appointmentId = setup.Appointment.Id, content });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<ClinicalRecordDto>(Json, Ct))!;
    }

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response, HttpStatusCode expected = HttpStatusCode.OK)
    {
        Assert.Equal(expected, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<T>(Json, Ct))!;
    }

    private async Task<string> RawColumnAsync(string sql)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await db.Database.SqlQueryRaw<string>(sql).SingleAsync(Ct);
    }

    private async Task<string> StoragePathAsync(Guid audioId)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var key = await db.AudioRecordings.IgnoreQueryFilters([AppDbContext.TenantFilter])
            .Where(a => a.Id == audioId)
            .Select(a => a.StorageKey)
            .SingleAsync(Ct);
        return Path.Combine(factory.AudioRootPath, $"{key:N}.bin");
    }

    private static MultipartFormDataContent AudioForm(bool consent = true, string contentType = "audio/webm;codecs=opus", string fileName = "gravacao.webm", byte[]? bytes = null)
    {
        var file = new ByteArrayContent(bytes ?? FakeWebm());
        file.Headers.ContentType = MediaTypeHeaderValue.Parse(contentType);
        return new MultipartFormDataContent
        {
            { file, "file", fileName },
            { new StringContent(consent ? "true" : "false"), "consentConfirmed" },
            { new StringContent("12"), "durationSeconds" },
        };
    }

    /// <summary>Assinatura EBML de WebM seguida de um marcador de texto para inspecionar o disco.</summary>
    private static byte[] FakeWebm() =>
        [0x1A, 0x45, 0xDF, 0xA3, .. Encoding.ASCII.GetBytes(AudioMarker), .. new byte[2048]];

    private async Task<HttpResponseMessage> UploadAsync(TestSession session, Guid appointmentId, MultipartFormDataContent form)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/appointments/{appointmentId}/audio") { Content = form };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", session.AccessToken);
        return await _client.SendAsync(request, Ct);
    }

    [MySqlFact]
    public async Task Record_lifecycle_draft_finalize_and_addendum_with_content_encrypted_in_database()
    {
        var setup = await CreateSetupAsync();
        var psychologist = setup.Clinic.Psychologist;

        var created = await CreateRecordAsync(setup);
        Assert.Equal(ClinicalRecordStatus.Draft, created.Status);
        Assert.Equal(ClinicalText, created.Content);
        Assert.True(created.Permissions.CanEdit);

        // O conteúdo gravado no MySQL é ilegível.
        var raw = await RawColumnAsync($"SELECT ContentProtected AS Value FROM ClinicalRecords WHERE Id = '{created.Id}'");
        Assert.DoesNotContain("ansiedade", raw, StringComparison.OrdinalIgnoreCase);
        Assert.NotEqual(ClinicalText, raw);

        var updated = await ReadAsync<ClinicalRecordDto>(await _client.SendAsync(HttpMethod.Put, $"/api/clinical-records/{created.Id}",
            psychologist.AccessToken, body: new { content = ClinicalText + " Retorno em 15 dias." }));
        Assert.EndsWith("Retorno em 15 dias.", updated.Content, StringComparison.Ordinal);

        var finalized = await ReadAsync<ClinicalRecordDto>(await _client.SendAsync(HttpMethod.Post, $"/api/clinical-records/{created.Id}/finalize", psychologist.AccessToken));
        Assert.Equal(ClinicalRecordStatus.Finalized, finalized.Status);
        Assert.NotNull(finalized.FinalizedAtUtc);
        Assert.False(finalized.Permissions.CanEdit);
        Assert.True(finalized.Permissions.CanAddAddendum);

        // Finalizado não é sobrescrito.
        var overwrite = await _client.SendAsync(HttpMethod.Put, $"/api/clinical-records/{created.Id}", psychologist.AccessToken, body: new { content = "sobrescrita" });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, overwrite.StatusCode);

        var withAddendum = await ReadAsync<ClinicalRecordDto>(await _client.SendAsync(HttpMethod.Post, $"/api/clinical-records/{created.Id}/addenda",
            psychologist.AccessToken, body: new { content = "Correção: técnica 4-7-8.", reason = "Detalhe omitido no registro" }));
        var addendum = Assert.Single(withAddendum.Addenda);
        Assert.Equal("Correção: técnica 4-7-8.", addendum.Content);
        Assert.Equal("Detalhe omitido no registro", addendum.Reason);
        Assert.EndsWith("Retorno em 15 dias.", withAddendum.Content, StringComparison.Ordinal);

        var rawAddendum = await RawColumnAsync($"SELECT CONCAT(ContentProtected, ReasonProtected) AS Value FROM ClinicalRecordAddenda WHERE ClinicalRecordId = '{created.Id}'");
        Assert.DoesNotContain("técnica", rawAddendum, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("omitido", rawAddendum, StringComparison.OrdinalIgnoreCase);

        // Registro da consulta e listagem do prontuário.
        var forAppointment = await ReadAsync<ClinicalRecordDto>(await _client.SendAsync(HttpMethod.Get,
            $"/api/appointments/{setup.Appointment.Id}/clinical-record", psychologist.AccessToken));
        Assert.Equal(created.Id, forAppointment.Id);
        var list = await ReadAsync<List<ClinicalRecordSummaryDto>>(await _client.SendAsync(HttpMethod.Get, $"/api/patients/{setup.PatientId}/clinical-records", psychologist.AccessToken));
        Assert.Equal(1, Assert.Single(list).AddendaCount);
    }

    [MySqlFact]
    public async Task Next_session_notes_are_encrypted_frozen_on_finalize_and_shown_in_the_following_session()
    {
        const string Notes = "Retomar o diário de humor fictício e a técnica de respiração.";
        var setup = await CreateSetupAsync();
        var psychologist = setup.Clinic.Psychologist;

        var created = await ReadAsync<ClinicalRecordDto>(await _client.SendAsync(HttpMethod.Post, $"/api/patients/{setup.PatientId}/clinical-records",
            psychologist.AccessToken, body: new { appointmentId = setup.Appointment.Id, content = ClinicalText, nextSessionNotes = "  rascunho inicial  " }), HttpStatusCode.Created);
        Assert.Equal("rascunho inicial", created.NextSessionNotes);

        var updated = await ReadAsync<ClinicalRecordDto>(await _client.SendAsync(HttpMethod.Put, $"/api/clinical-records/{created.Id}",
            psychologist.AccessToken, body: new { content = ClinicalText, nextSessionNotes = Notes }));
        Assert.Equal(Notes, updated.NextSessionNotes);

        var raw = await RawColumnAsync($"SELECT NextSessionNotesProtected AS Value FROM ClinicalRecords WHERE Id = '{created.Id}'");
        Assert.DoesNotContain("diário", raw, StringComparison.OrdinalIgnoreCase);

        var tooLong = await _client.SendAsync(HttpMethod.Put, $"/api/clinical-records/{created.Id}", psychologist.AccessToken,
            body: new { content = ClinicalText, nextSessionNotes = new string('x', ClinicalLimits.NextSessionNotesMaxLength + 1) });
        Assert.Equal(HttpStatusCode.BadRequest, tooLong.StatusCode);

        // Consulta seguinte do mesmo paciente, uma semana depois.
        var next = await ReadAsync<AppointmentDto>(await _client.SendAsync(HttpMethod.Post, "/api/appointments", setup.Clinic.Receptionist.AccessToken, body: new
        {
            patientId = setup.PatientId,
            professionalUserId = psychologist.Session.User.Id,
            startsAt = Session.AddDays(7),
            durationMinutes = 50,
            modality = "InPerson",
            price = 200m,
        }), HttpStatusCode.Created);
        var contextUrl = $"/api/appointments/{next.Id}/clinical-context";

        // Rascunho ainda não vale como sessão anterior.
        var beforeFinalize = await ReadAsync<ClinicalSessionContextDto>(await _client.SendAsync(HttpMethod.Get, contextUrl, psychologist.AccessToken));
        Assert.Null(beforeFinalize.Previous);
        Assert.Equal(1, beforeFinalize.SessionNumber);

        await ReadAsync<ClinicalRecordDto>(await _client.SendAsync(HttpMethod.Post, $"/api/clinical-records/{created.Id}/finalize", psychologist.AccessToken));
        var frozen = await _client.SendAsync(HttpMethod.Put, $"/api/clinical-records/{created.Id}", psychologist.AccessToken,
            body: new { content = ClinicalText, nextSessionNotes = "alterado depois" });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, frozen.StatusCode);

        var context = await ReadAsync<ClinicalSessionContextDto>(await _client.SendAsync(HttpMethod.Get, contextUrl, psychologist.AccessToken));
        Assert.NotNull(context.Previous);
        Assert.Equal(created.Id, context.Previous.RecordId);
        Assert.Equal(setup.Appointment.Id, context.Previous.AppointmentId);
        Assert.Equal(Notes, context.Previous.NextSessionNotes);
        Assert.Equal(Session.UtcDateTime, context.Previous.SessionAtUtc);

        // A própria consulta do registro não enxerga a si mesma como "anterior".
        var sameSession = await ReadAsync<ClinicalSessionContextDto>(await _client.SendAsync(HttpMethod.Get,
            $"/api/appointments/{setup.Appointment.Id}/clinical-context", psychologist.AccessToken));
        Assert.Null(sameSession.Previous);
        Assert.Equal(next.StartsAtUtc, sameSession.NextAppointmentAtUtc);

        // Outro psicólogo vinculado lê o finalizado; papéis administrativos não.
        var coAssigned = await ReadAsync<ClinicalSessionContextDto>(await _client.SendAsync(HttpMethod.Get, contextUrl, setup.Clinic.OtherPsychologist.AccessToken));
        Assert.Equal(Notes, coAssigned.Previous?.NextSessionNotes);
        Assert.Equal(HttpStatusCode.Forbidden, (await _client.SendAsync(HttpMethod.Get, contextUrl, setup.Clinic.Receptionist.AccessToken)).StatusCode);

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var views = await db.AuditLogs.IgnoreQueryFilters([AppDbContext.TenantFilter])
            .Where(a => a.EntityId == created.Id.ToString() && a.Action == "clinical.record.next-session-viewed")
            .ToListAsync(Ct);
        Assert.Equal(2, views.Count);
        Assert.All(views, l => Assert.DoesNotContain("diário", l.MetadataJson ?? string.Empty, StringComparison.OrdinalIgnoreCase));
    }

    [MySqlFact]
    public async Task Administrative_roles_are_denied_clinical_content_and_audio()
    {
        var setup = await CreateSetupAsync();
        var record = await CreateRecordAsync(setup);
        var audio = await ReadAsync<AudioRecordingDto>(await UploadAsync(setup.Clinic.Psychologist, setup.Appointment.Id, AudioForm()), HttpStatusCode.Created);

        foreach (var session in new[] { setup.Clinic.Owner, setup.Clinic.ClinicAdmin, setup.Clinic.Receptionist, setup.Clinic.Financial })
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await _client.SendAsync(HttpMethod.Get, $"/api/patients/{setup.PatientId}/clinical-records", session.AccessToken)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await _client.SendAsync(HttpMethod.Get, $"/api/clinical-records/{record.Id}", session.AccessToken)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await _client.SendAsync(HttpMethod.Post, $"/api/patients/{setup.PatientId}/clinical-records", session.AccessToken,
                body: new { content = "tentativa" })).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await _client.SendAsync(HttpMethod.Get, $"/api/appointments/{setup.Appointment.Id}/audio", session.AccessToken)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await _client.SendAsync(HttpMethod.Get, $"/api/audio/{audio.Id}", session.AccessToken)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await UploadAsync(session, setup.Appointment.Id, AudioForm())).StatusCode);
        }

        // A resposta de acesso negado não traz conteúdo clínico.
        var denied = await _client.SendAsync(HttpMethod.Get, $"/api/clinical-records/{record.Id}", setup.Clinic.Receptionist.AccessToken);
        Assert.DoesNotContain("ansiedade", await denied.Content.ReadAsStringAsync(Ct), StringComparison.OrdinalIgnoreCase);
    }

    [MySqlFact]
    public async Task Psychologist_without_assignment_cannot_access_and_ending_assignment_revokes_access()
    {
        var setup = await CreateSetupAsync();
        var record = await CreateRecordAsync(setup);
        await _client.SendAsync(HttpMethod.Post, $"/api/clinical-records/{record.Id}/finalize", setup.Clinic.Psychologist.AccessToken);

        var outsider = await AddMemberAndLoginAsync(_client, setup.Clinic.Owner, "psi3", Domain.Enums.OrganizationRole.Psychologist);
        Assert.Equal(HttpStatusCode.NotFound, (await _client.SendAsync(HttpMethod.Get, $"/api/clinical-records/{record.Id}", outsider.AccessToken)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _client.SendAsync(HttpMethod.Get, $"/api/patients/{setup.PatientId}/clinical-records", outsider.AccessToken)).StatusCode);

        // Encerrar o vínculo remove o acesso imediatamente.
        var psychologistId = setup.Clinic.Psychologist.Session.User.Id;
        await _client.SendAsync(HttpMethod.Delete, $"/api/patients/{setup.PatientId}/assignments/{psychologistId}", setup.Clinic.Receptionist.AccessToken);
        Assert.Equal(HttpStatusCode.NotFound, (await _client.SendAsync(HttpMethod.Get, $"/api/clinical-records/{record.Id}", setup.Clinic.Psychologist.AccessToken)).StatusCode);
    }

    [MySqlFact]
    public async Task Co_assigned_psychologist_reads_finalized_records_only_and_cannot_change_them()
    {
        var setup = await CreateSetupAsync();
        var colleague = setup.Clinic.OtherPsychologist;
        var record = await CreateRecordAsync(setup);

        // Rascunho de outro profissional não aparece.
        Assert.Equal(HttpStatusCode.NotFound, (await _client.SendAsync(HttpMethod.Get, $"/api/clinical-records/{record.Id}", colleague.AccessToken)).StatusCode);
        Assert.Empty(await ReadAsync<List<ClinicalRecordSummaryDto>>(await _client.SendAsync(HttpMethod.Get, $"/api/patients/{setup.PatientId}/clinical-records", colleague.AccessToken)));

        await _client.SendAsync(HttpMethod.Post, $"/api/clinical-records/{record.Id}/finalize", setup.Clinic.Psychologist.AccessToken);

        var read = await ReadAsync<ClinicalRecordDto>(await _client.SendAsync(HttpMethod.Get, $"/api/clinical-records/{record.Id}", colleague.AccessToken));
        Assert.Equal(ClinicalText, read.Content);
        Assert.False(read.Permissions.CanAddAddendum);
        Assert.Equal(HttpStatusCode.Forbidden, (await _client.SendAsync(HttpMethod.Post, $"/api/clinical-records/{record.Id}/addenda", colleague.AccessToken,
            body: new { content = "adendo indevido", reason = "teste" })).StatusCode);

        // O colega não registra atendimento em consulta de outro profissional.
        var other = await _client.SendAsync(HttpMethod.Post, $"/api/patients/{setup.PatientId}/clinical-records", colleague.AccessToken,
            body: new { appointmentId = setup.Appointment.Id, content = "registro" });
        Assert.Equal(HttpStatusCode.Forbidden, other.StatusCode);
    }

    [MySqlFact]
    public async Task Record_rules_one_per_appointment_and_appointment_must_match_patient()
    {
        var setup = await CreateSetupAsync();
        await CreateRecordAsync(setup);

        var duplicate = await _client.SendAsync(HttpMethod.Post, $"/api/patients/{setup.PatientId}/clinical-records", setup.Clinic.Psychologist.AccessToken,
            body: new { appointmentId = setup.Appointment.Id, content = "segundo" });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, duplicate.StatusCode);

        var otherPatient = await CreatePatientAsync(_client, setup.Clinic.Receptionist, "Outro Paciente", [setup.Clinic.Psychologist.Session.User.Id]);
        var mismatch = await _client.SendAsync(HttpMethod.Post, $"/api/patients/{otherPatient.Id}/clinical-records", setup.Clinic.Psychologist.AccessToken,
            body: new { appointmentId = setup.Appointment.Id, content = "consulta de outro paciente" });
        Assert.Equal("A consulta informada não é deste paciente.", (await mismatch.Content.ReadFromJsonAsync<ProblemDetails>(Ct))?.Detail);

        var empty = await _client.SendAsync(HttpMethod.Post, $"/api/patients/{setup.PatientId}/clinical-records", setup.Clinic.Psychologist.AccessToken, body: new { content = "" });
        Assert.Equal(HttpStatusCode.BadRequest, empty.StatusCode);
    }

    [MySqlFact]
    public async Task Audio_is_encrypted_on_disk_and_played_back_only_through_authorized_endpoint()
    {
        var setup = await CreateSetupAsync();
        var psychologist = setup.Clinic.Psychologist;

        var noConsent = await UploadAsync(psychologist, setup.Appointment.Id, AudioForm(consent: false));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, noConsent.StatusCode);

        var wrongFormat = await UploadAsync(psychologist, setup.Appointment.Id, AudioForm(bytes: Encoding.UTF8.GetBytes("não é áudio")));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, wrongFormat.StatusCode);

        var audio = await ReadAsync<AudioRecordingDto>(await UploadAsync(psychologist, setup.Appointment.Id, AudioForm()), HttpStatusCode.Created);
        Assert.Equal("audio/webm", audio.ContentType);
        Assert.Equal(FakeWebm().Length, audio.SizeBytes);
        Assert.Equal(12, audio.DurationSeconds);
        Assert.True(audio.CanDelete);

        // Arquivo em disco: nome = GUID aleatório, conteúdo criptografado (assinatura e marcador ausentes).
        var onDisk = await File.ReadAllBytesAsync(await StoragePathAsync(audio.Id), Ct);
        Assert.False(onDisk.AsSpan().StartsWith(FakeWebm().AsSpan(0, 4)));
        Assert.DoesNotContain(AudioMarker, Encoding.Latin1.GetString(onDisk), StringComparison.Ordinal);

        var playback = await _client.SendAsync(HttpMethod.Get, $"/api/audio/{audio.Id}", psychologist.AccessToken);
        Assert.Equal(HttpStatusCode.OK, playback.StatusCode);
        Assert.Equal("audio/webm", playback.Content.Headers.ContentType?.MediaType);
        Assert.Equal(FakeWebm(), await playback.Content.ReadAsByteArrayAsync(Ct));
        Assert.True(playback.Headers.CacheControl?.NoStore);

        using var range = new HttpRequestMessage(HttpMethod.Get, $"/api/audio/{audio.Id}");
        range.Headers.Authorization = new AuthenticationHeaderValue("Bearer", psychologist.AccessToken);
        range.Headers.Range = new RangeHeaderValue(0, 3);
        var partial = await _client.SendAsync(range, Ct);
        Assert.Equal(HttpStatusCode.PartialContent, partial.StatusCode);
        Assert.Equal(FakeWebm()[..4], await partial.Content.ReadAsByteArrayAsync(Ct));

        Assert.Single(await ReadAsync<List<AudioRecordingDto>>(await _client.SendAsync(HttpMethod.Get, $"/api/appointments/{setup.Appointment.Id}/audio", psychologist.AccessToken)));
    }

    [MySqlFact]
    public async Task Audio_upload_restricted_to_appointment_professional_and_delete_to_author()
    {
        var setup = await CreateSetupAsync();
        var colleague = setup.Clinic.OtherPsychologist;

        Assert.Equal(HttpStatusCode.Forbidden, (await UploadAsync(colleague, setup.Appointment.Id, AudioForm())).StatusCode);

        var audio = await ReadAsync<AudioRecordingDto>(await UploadAsync(setup.Clinic.Psychologist, setup.Appointment.Id, AudioForm()), HttpStatusCode.Created);
        Assert.Equal(HttpStatusCode.OK, (await _client.SendAsync(HttpMethod.Get, $"/api/audio/{audio.Id}", colleague.AccessToken)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await _client.SendAsync(HttpMethod.Delete, $"/api/audio/{audio.Id}", colleague.AccessToken)).StatusCode);

        var storagePath = await StoragePathAsync(audio.Id);
        Assert.True(File.Exists(storagePath));
        Assert.Equal(HttpStatusCode.NoContent, (await _client.SendAsync(HttpMethod.Delete, $"/api/audio/{audio.Id}", setup.Clinic.Psychologist.AccessToken)).StatusCode);
        Assert.False(File.Exists(storagePath));
        Assert.Equal(HttpStatusCode.NotFound, (await _client.SendAsync(HttpMethod.Get, $"/api/audio/{audio.Id}", setup.Clinic.Psychologist.AccessToken)).StatusCode);
    }

    [MySqlFact]
    public async Task Other_tenant_psychologist_cannot_reach_clinical_data()
    {
        var setup = await CreateSetupAsync();
        var record = await CreateRecordAsync(setup);
        var audio = await ReadAsync<AudioRecordingDto>(await UploadAsync(setup.Clinic.Psychologist, setup.Appointment.Id, AudioForm()), HttpStatusCode.Created);
        var otherTenant = await RegisterAsync(_client);

        Assert.Equal(HttpStatusCode.NotFound, (await _client.SendAsync(HttpMethod.Get, $"/api/clinical-records/{record.Id}", otherTenant.AccessToken)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _client.SendAsync(HttpMethod.Get, $"/api/patients/{setup.PatientId}/clinical-records", otherTenant.AccessToken)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _client.SendAsync(HttpMethod.Get, $"/api/audio/{audio.Id}", otherTenant.AccessToken)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _client.SendAsync(HttpMethod.Delete, $"/api/audio/{audio.Id}", otherTenant.AccessToken)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await UploadAsync(otherTenant, setup.Appointment.Id, AudioForm())).StatusCode);
    }

    [MySqlFact]
    public async Task Tampered_ciphertext_returns_generic_error_without_partial_content()
    {
        var setup = await CreateSetupAsync();
        var record = await CreateRecordAsync(setup);

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"UPDATE ClinicalRecords SET ContentProtected = CONCAT(SUBSTRING(ContentProtected, 1, 40), 'XX', SUBSTRING(ContentProtected, 43)) WHERE Id = {record.Id}", Ct);
        }

        var response = await _client.SendAsync(HttpMethod.Get, $"/api/clinical-records/{record.Id}", setup.Clinic.Psychologist.AccessToken);
        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync(Ct);
        Assert.Contains("O conteúdo protegido não pôde ser lido neste ambiente.", body, StringComparison.Ordinal);
        Assert.DoesNotContain("ansiedade", body, StringComparison.OrdinalIgnoreCase);
    }

    [MySqlFact]
    public async Task Reading_clinical_content_is_audited_without_copying_content()
    {
        var setup = await CreateSetupAsync();
        var record = await CreateRecordAsync(setup);
        await _client.SendAsync(HttpMethod.Get, $"/api/clinical-records/{record.Id}", setup.Clinic.Psychologist.AccessToken);

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var logs = await db.AuditLogs.IgnoreQueryFilters([AppDbContext.TenantFilter])
            .Where(a => a.EntityId == record.Id.ToString())
            .ToListAsync(Ct);

        Assert.Contains(logs, l => l.Action == "clinical.record.created" && l.ActorUserId == setup.Clinic.Psychologist.Session.User.Id);
        Assert.Contains(logs, l => l.Action == "clinical.record.viewed");
        Assert.All(logs, l => Assert.DoesNotContain("ansiedade", l.MetadataJson ?? string.Empty, StringComparison.OrdinalIgnoreCase));
    }

    [MySqlFact]
    public async Task Appointment_and_patient_expose_clinical_access_flag_only_to_the_assigned_psychologist()
    {
        var setup = await CreateSetupAsync();

        var asPsychologist = await ReadAsync<AppointmentDto>(await _client.SendAsync(HttpMethod.Get, $"/api/appointments/{setup.Appointment.Id}", setup.Clinic.Psychologist.AccessToken));
        Assert.True(asPsychologist.Permissions.CanAccessClinical);

        var patientForReceptionist = await _client.SendAsync(HttpMethod.Get, $"/api/patients/{setup.PatientId}", setup.Clinic.Receptionist.AccessToken);
        Assert.Contains("\"canAccessClinical\":false", await patientForReceptionist.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        var patientForPsychologist = await _client.SendAsync(HttpMethod.Get, $"/api/patients/{setup.PatientId}", setup.Clinic.Psychologist.AccessToken);
        Assert.Contains("\"canAccessClinical\":true", await patientForPsychologist.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
    }
}
