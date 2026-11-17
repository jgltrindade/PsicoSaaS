using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PsicoSaaS.Application.Appointments;
using PsicoSaaS.Application.Clinical;
using PsicoSaaS.Infrastructure.LocalData;
using PsicoSaaS.Infrastructure.Persistence;
using PsicoSaaS.Tests.Integration.Infrastructure;
using static PsicoSaaS.Tests.Integration.Infrastructure.ApiTestClient;
using static PsicoSaaS.Tests.Integration.Infrastructure.ClinicScenario;

namespace PsicoSaaS.Tests.Integration;

/// <summary>
/// A verificação usada após backup/restauração (<c>--verify-protected-data</c>) detecta áudio
/// ausente e conteúdo que não abre com o key ring atual. O banco de testes é compartilhado, então
/// as asserções comparam contagens antes e depois.
/// </summary>
[Collection(MySqlTestGroup.Name)]
public sealed class ProtectedDataVerifierTests(PsicoSaaSApiFactory factory)
{
    private readonly HttpClient _client = factory.CreateApiClient();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private async Task<ProtectedDataReport> VerifyAsync()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<ProtectedDataVerifier>().VerifyAsync(Ct);
    }

    [MySqlFact]
    public async Task Verifier_detects_missing_audio_and_unreadable_records()
    {
        var clinic = await ClinicScenario.CreateAsync(_client);
        var psychologist = clinic.Psychologist;
        var patient = await CreatePatientAsync(_client, clinic.Receptionist, "Paciente Verificação", [psychologist.Session.User.Id]);
        var appointment = (await (await _client.SendAsync(HttpMethod.Post, "/api/appointments", clinic.Receptionist.AccessToken, body: new
        {
            patientId = patient.Id,
            professionalUserId = psychologist.Session.User.Id,
            startsAt = DateTimeOffset.UtcNow.AddDays(-2),
            durationMinutes = 50,
            modality = "Online",
            price = 100m,
        })).Content.ReadFromJsonAsync<AppointmentDto>(Json, Ct))!;

        var record = (await (await _client.SendAsync(HttpMethod.Post, $"/api/patients/{patient.Id}/clinical-records", psychologist.AccessToken,
            body: new { appointmentId = appointment.Id, content = "Texto fictício para verificação." })).Content.ReadFromJsonAsync<ClinicalRecordDto>(Json, Ct))!;

        var file = new ByteArrayContent([0x1A, 0x45, 0xDF, 0xA3, .. Encoding.ASCII.GetBytes("VERIFICACAO"), .. new byte[512]]);
        file.Headers.ContentType = MediaTypeHeaderValue.Parse("audio/webm");
        using var form = new MultipartFormDataContent { { file, "file", "a.webm" }, { new StringContent("true"), "consentConfirmed" } };
        using var upload = new HttpRequestMessage(HttpMethod.Post, $"/api/appointments/{appointment.Id}/audio") { Content = form };
        upload.Headers.Authorization = new AuthenticationHeaderValue("Bearer", psychologist.AccessToken);
        var audio = (await (await _client.SendAsync(upload, Ct)).Content.ReadFromJsonAsync<AudioRecordingDto>(Json, Ct))!;

        var before = await VerifyAsync();
        Assert.True(before.Records >= 1 && before.AudioFiles >= 1);

        // Áudio apagado do disco (ex.: restauração incompleta).
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var key = await db.AudioRecordings.IgnoreQueryFilters([AppDbContext.TenantFilter])
                .Where(a => a.Id == audio.Id).Select(a => a.StorageKey).SingleAsync(Ct);
            File.Delete(Path.Combine(factory.AudioRootPath, $"{key:N}.bin"));

            // Conteúdo protegido por outra chave/adulterado.
            await db.Database.ExecuteSqlAsync(
                $"UPDATE ClinicalRecords SET ContentProtected = CONCAT(ContentProtected, 'x') WHERE Id = {record.Id.ToString()}", Ct);
        }

        var after = await VerifyAsync();
        Assert.Equal(before.AudioMissing + 1, after.AudioMissing);
        Assert.Equal(before.RecordsUnreadable + 1, after.RecordsUnreadable);
        Assert.False(after.IsHealthy);
        Assert.Equal(HttpStatusCode.InternalServerError,
            (await _client.SendAsync(HttpMethod.Get, $"/api/clinical-records/{record.Id}", psychologist.AccessToken)).StatusCode);
    }
}
