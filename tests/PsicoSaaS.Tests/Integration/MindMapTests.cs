using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PsicoSaaS.Application.Appointments;
using PsicoSaaS.Application.Clinical;
using PsicoSaaS.Application.MindMaps;
using PsicoSaaS.Infrastructure.Persistence;
using PsicoSaaS.Tests.Integration.Infrastructure;
using static PsicoSaaS.Tests.Integration.Infrastructure.ApiTestClient;
using static PsicoSaaS.Tests.Integration.Infrastructure.ClinicScenario;

namespace PsicoSaaS.Tests.Integration;

/// <summary>Mapa mental ponta a ponta: sigilo clínico, isolamento, criptografia, anexos e versão.</summary>
[Collection(MySqlTestGroup.Name)]
public sealed class MindMapTests(PsicoSaaSApiFactory factory)
{
    private const string SecretNote = "NOTA-CLINICA-FICTICIA-DO-MAPA";
    private static readonly DateTimeOffset Session = new(2030, 3, 4, 10, 0, 0, TimeSpan.FromHours(-3));

    private readonly HttpClient _client = factory.CreateApiClient();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed record Setup(ClinicScenario Clinic, Guid PatientId, Guid OtherPatientId, AppointmentDto Appointment);

    /// <summary>Paciente vinculado só ao Psicólogo 1 (com consulta); outro paciente também dele.</summary>
    private async Task<Setup> CreateSetupAsync()
    {
        var clinic = await ClinicScenario.CreateAsync(_client);
        var psychologistId = clinic.Psychologist.Session.User.Id;
        var patient = await CreatePatientAsync(_client, clinic.Receptionist, "Paciente do Mapa", [psychologistId]);
        var other = await CreatePatientAsync(_client, clinic.Receptionist, "Outro Paciente", [psychologistId]);

        var response = await _client.SendAsync(HttpMethod.Post, "/api/appointments", clinic.Receptionist.AccessToken, body: new
        {
            patientId = patient.Id,
            professionalUserId = psychologistId,
            startsAt = Session,
            durationMinutes = 50,
            modality = "InPerson",
            price = 200m,
        });
        var appointment = await ReadAsync<AppointmentDto>(response, HttpStatusCode.Created);
        return new Setup(clinic, patient.Id, other.Id, appointment);
    }

    private static object Note(string id, string title) => new { id, kind = "note", x = 10, y = 20, title, color = "yellow" };

    private Task<HttpResponseMessage> SaveAsync(TestSession session, Guid patientId, int version, object[] nodes, object[]? edges = null) =>
        _client.SendAsync(HttpMethod.Put, $"/api/patients/{patientId}/mind-map", session.AccessToken,
            body: new { version, nodes, edges = edges ?? [] });

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response, HttpStatusCode expected = HttpStatusCode.OK)
    {
        Assert.Equal(expected, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<T>(Json, Ct))!;
    }

    private async Task<HttpResponseMessage> UploadAsync(TestSession session, string url, byte[] bytes, string fileName, string contentType, params (string Name, string Value)[] fields)
    {
        var file = new ByteArrayContent(bytes);
        file.Headers.ContentType = MediaTypeHeaderValue.Parse(contentType);
        var form = new MultipartFormDataContent { { file, "file", fileName } };
        foreach (var (name, value) in fields)
        {
            form.Add(new StringContent(value), name);
        }

        using var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = form };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", session.AccessToken);
        return await _client.SendAsync(request, Ct);
    }

    private static byte[] FakePng() => [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, .. Encoding.ASCII.GetBytes("IMAGEM-FICTICIA"), .. new byte[512]];

    [MySqlFact]
    public async Task Assigned_psychologist_creates_and_updates_the_map_with_content_encrypted_in_database()
    {
        var setup = await CreateSetupAsync();
        var psychologist = setup.Clinic.Psychologist;

        var empty = await ReadAsync<MindMapDto>(await _client.SendAsync(HttpMethod.Get, $"/api/patients/{setup.PatientId}/mind-map", psychologist.AccessToken));
        Assert.Equal(0, empty.Version);

        var created = await ReadAsync<MindMapDto>(await SaveAsync(psychologist, setup.PatientId, 0,
            [new { id = "foco", kind = "focus", x = 0, y = 0, title = "Rotina" }, Note("n1", SecretNote)],
            [new { id = "e1", from = "foco", to = "n1" }]));
        Assert.Equal(1, created.Version);
        Assert.Equal(2, created.Nodes.Count);
        Assert.Equal("Membro psi1", created.UpdatedByName);

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var raw = await db.Database.SqlQueryRaw<string>(
                "SELECT ContentProtected AS Value FROM PatientMindMaps WHERE PatientId = {0}", setup.PatientId).SingleAsync(Ct);
            Assert.StartsWith("CfDJ8", raw, StringComparison.Ordinal);
            Assert.DoesNotContain(SecretNote, raw, StringComparison.Ordinal);
        }

        var updated = await ReadAsync<MindMapDto>(await SaveAsync(psychologist, setup.PatientId, 1, [Note("n1", "Atualizada")]));
        Assert.Equal(2, updated.Version);

        // Gravação a partir de uma versão antiga (outra aba) é recusada.
        Assert.Equal(HttpStatusCode.Conflict, (await SaveAsync(psychologist, setup.PatientId, 1, [Note("n1", "Atrasada")])).StatusCode);
    }

    [MySqlFact]
    public async Task Only_assigned_psychologists_reach_the_map()
    {
        var setup = await CreateSetupAsync();
        await SaveAsync(setup.Clinic.Psychologist, setup.PatientId, 0, [Note("n1", SecretNote)]);
        var url = $"/api/patients/{setup.PatientId}/mind-map";

        foreach (var session in new[] { setup.Clinic.Owner, setup.Clinic.ClinicAdmin, setup.Clinic.Receptionist, setup.Clinic.Financial })
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await _client.SendAsync(HttpMethod.Get, url, session.AccessToken)).StatusCode);
        }

        // Psicólogo da mesma clínica sem vínculo, e psicólogo de outra organização: o paciente "não existe".
        Assert.Equal(HttpStatusCode.NotFound, (await _client.SendAsync(HttpMethod.Get, url, setup.Clinic.OtherPsychologist.AccessToken)).StatusCode);
        var otherTenant = await RegisterAsync(_client);
        Assert.Equal(HttpStatusCode.NotFound, (await _client.SendAsync(HttpMethod.Get, url, otherTenant.AccessToken)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await SaveAsync(otherTenant, setup.PatientId, 0, [Note("x", "invasão")])).StatusCode);
    }

    [MySqlFact]
    public async Task Attachments_come_only_from_the_same_patient_and_images_are_served_decrypted()
    {
        var setup = await CreateSetupAsync();
        var psychologist = setup.Clinic.Psychologist;

        // Registro finalizado e áudio do atendimento do paciente.
        var record = await ReadAsync<ClinicalRecordDto>(await _client.SendAsync(HttpMethod.Post, $"/api/patients/{setup.PatientId}/clinical-records",
            psychologist.AccessToken, body: new { appointmentId = setup.Appointment.Id, content = "Registro fictício para o mapa." }), HttpStatusCode.Created);
        await ReadAsync<ClinicalRecordDto>(await _client.SendAsync(HttpMethod.Post, $"/api/clinical-records/{record.Id}/finalize", psychologist.AccessToken));
        var audio = await ReadAsync<AudioRecordingDto>(await UploadAsync(psychologist, $"/api/appointments/{setup.Appointment.Id}/audio",
            [0x1A, 0x45, 0xDF, 0xA3, .. new byte[256]], "sessao.webm", "audio/webm", ("consentConfirmed", "true")), HttpStatusCode.Created);
        var image = await ReadAsync<MindMapImageDto>(await UploadAsync(psychologist, $"/api/patients/{setup.PatientId}/mind-map/images",
            FakePng(), "desenho.png", "image/png"), HttpStatusCode.Created);

        var material = await ReadAsync<MindMapMaterialDto>(await _client.SendAsync(HttpMethod.Get, $"/api/patients/{setup.PatientId}/mind-map/material", psychologist.AccessToken));
        Assert.Equal(record.Id, Assert.Single(material.Records).Id);
        Assert.Equal(audio.Id, Assert.Single(material.Audios).Id);
        Assert.Equal(image.Id, Assert.Single(material.Images).Id);

        var saved = await SaveAsync(psychologist, setup.PatientId, 0,
        [
            new { id = "a", kind = "audio", x = 0, y = 0, audioId = audio.Id },
            new { id = "i", kind = "image", x = 100, y = 0, imageId = image.Id },
            new { id = "t", kind = "excerpt", x = 200, y = 0, recordId = record.Id, text = "para o mapa" },
        ]);
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);

        // O mesmo material referenciado no mapa de outro paciente é recusado.
        var crossPatient = await SaveAsync(psychologist, setup.OtherPatientId, 0, [new { id = "a", kind = "audio", x = 0, y = 0, audioId = audio.Id }]);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, crossPatient.StatusCode);
        Assert.Contains("mindmap.attachment-invalid", await crossPatient.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);

        // Imagem: volta igual para o psicólogo vinculado; criptografada no banco; recusada a quem não pode.
        var download = await _client.SendAsync(HttpMethod.Get, $"/api/mind-map-images/{image.Id}", psychologist.AccessToken);
        Assert.Equal(HttpStatusCode.OK, download.StatusCode);
        Assert.Equal("image/png", download.Content.Headers.ContentType?.MediaType);
        Assert.Equal(FakePng(), await download.Content.ReadAsByteArrayAsync(Ct));
        Assert.Equal(HttpStatusCode.NotFound, (await _client.SendAsync(HttpMethod.Get, $"/api/mind-map-images/{image.Id}", setup.Clinic.OtherPsychologist.AccessToken)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await _client.SendAsync(HttpMethod.Get, $"/api/mind-map-images/{image.Id}", setup.Clinic.Receptionist.AccessToken)).StatusCode);

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var stored = await db.MindMapImages.IgnoreQueryFilters([AppDbContext.TenantFilter]).Where(i => i.Id == image.Id).Select(i => i.ContentProtected).SingleAsync(Ct);
        Assert.False(stored.AsSpan().IndexOf("IMAGEM-FICTICIA"u8) >= 0, "a imagem não pode estar em claro no banco");
    }

    [MySqlFact]
    public async Task Non_image_upload_is_rejected_by_content_signature()
    {
        var setup = await CreateSetupAsync();
        var response = await UploadAsync(setup.Clinic.Psychologist, $"/api/patients/{setup.PatientId}/mind-map/images",
            Encoding.UTF8.GetBytes("<svg onload=alert(1)>"), "desenho.png", "image/png");

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Contains("mindmap.image-format", await response.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
    }
}
