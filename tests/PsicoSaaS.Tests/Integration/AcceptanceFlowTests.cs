using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PsicoSaaS.Application.Appointments;
using PsicoSaaS.Application.Clinical;
using PsicoSaaS.Application.Common;
using PsicoSaaS.Application.Dashboard;
using PsicoSaaS.Application.Finance;
using PsicoSaaS.Application.Patients;
using PsicoSaaS.Application.WhatsApp;
using PsicoSaaS.Domain.Entities;
using PsicoSaaS.Domain.Enums;
using PsicoSaaS.Infrastructure.Persistence;
using PsicoSaaS.Tests.Integration.Infrastructure;
using static PsicoSaaS.Tests.Integration.Infrastructure.ApiTestClient;
using static PsicoSaaS.Tests.Integration.Infrastructure.ClinicScenario;

namespace PsicoSaaS.Tests.Integration;

/// <summary>
/// Roteiro de aceite do MVP (seção 12.2 da especificação) executado de ponta a ponta pela API,
/// como uma clínica real usaria: CA-02 a CA-05 e CA-07 a CA-10. CA-01 (subir o ambiente pelo
/// README) é manual e CA-06 (reinício com o mesmo key ring DPAPI) é coberto pelos testes de
/// <c>ClinicalDataProtectorTests</c>.
/// </summary>
[Collection(MySqlTestGroup.Name)]
public sealed class AcceptanceFlowTests(PsicoSaaSApiFactory factory)
{
    private const string ClinicalText = "Paciente relata ansiedade antes de reuniões; combinada técnica de respiração.";
    private const string AudioMarker = "MARCADOR-AUDIO-ACEITE";

    private readonly HttpClient _client = factory.CreateApiClient();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response, HttpStatusCode expected = HttpStatusCode.OK)
    {
        Assert.Equal(expected, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<T>(Json, Ct))!;
    }

    [MySqlFact]
    public async Task Mvp_acceptance_script()
    {
        // CA-02: criar organização e autenticar (Owner sem papel clínico) e equipe com cada papel.
        var clinic = await ClinicScenario.CreateAsync(_client);
        var psychologistId = clinic.Psychologist.Session.User.Id;
        var reception = clinic.Receptionist;

        // CA-03: cadastrar, pesquisar e editar paciente.
        var patient = await CreatePatientAsync(_client, reception, "Helena Duarte Aceite", [psychologistId]);
        var search = await ReadAsync<PagedResult<PatientListItemDto>>(
            await _client.SendAsync(HttpMethod.Get, "/api/patients?search=duarte", reception.AccessToken));
        Assert.Equal(patient.Id, Assert.Single(search.Items).Id);
        var edited = await ReadAsync<PatientDetailDto>(await _client.SendAsync(HttpMethod.Put, $"/api/patients/{patient.Id}", reception.AccessToken,
            body: new { fullName = "Helena Duarte Aceite Silva", phone = "11987654321", status = "Active" }));
        Assert.Equal("Helena Duarte Aceite Silva", edited.FullName);

        // CA-04: agendar, cancelar e concluir consulta.
        var yesterday = DateTimeOffset.UtcNow.AddDays(-1);
        var session = await ReadAsync<AppointmentDto>(await _client.SendAsync(HttpMethod.Post, "/api/appointments", reception.AccessToken, body: new
        {
            patientId = patient.Id,
            professionalUserId = psychologistId,
            startsAt = yesterday,
            durationMinutes = 50,
            modality = "InPerson",
            price = 250m,
        }), HttpStatusCode.Created);
        var toCancel = await ReadAsync<AppointmentDto>(await _client.SendAsync(HttpMethod.Post, "/api/appointments", reception.AccessToken, body: new
        {
            patientId = patient.Id,
            professionalUserId = psychologistId,
            startsAt = DateTimeOffset.UtcNow.AddDays(7),
            durationMinutes = 50,
            modality = "Online",
            price = 250m,
        }), HttpStatusCode.Created);

        var cancelled = await ReadAsync<AppointmentDto>(await _client.SendAsync(HttpMethod.Post, $"/api/appointments/{toCancel.Id}/cancel",
            reception.AccessToken, body: new { reason = "Paciente pediu para desmarcar" }));
        Assert.Equal(AppointmentStatus.Cancelled, cancelled.Status);
        var completed = await ReadAsync<AppointmentDto>(await _client.SendAsync(HttpMethod.Post, $"/api/appointments/{session.Id}/complete", reception.AccessToken));
        Assert.Equal(AppointmentStatus.Completed, completed.Status);

        // CA-05: o psicólogo registra o texto clínico; no MySQL ele não aparece legível.
        var record = await ReadAsync<ClinicalRecordDto>(await _client.SendAsync(HttpMethod.Post, $"/api/patients/{patient.Id}/clinical-records",
            clinic.Psychologist.AccessToken, body: new { appointmentId = session.Id, content = ClinicalText }), HttpStatusCode.Created);
        await _client.SendAsync(HttpMethod.Post, $"/api/clinical-records/{record.Id}/finalize", clinic.Psychologist.AccessToken);

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var raw = await db.Database
                .SqlQuery<string>($"SELECT ContentProtected AS Value FROM ClinicalRecords WHERE Id = {record.Id.ToString()}")
                .SingleAsync(Ct);
            Assert.DoesNotContain("ansiedade", raw, StringComparison.OrdinalIgnoreCase);
        }

        var reread = await ReadAsync<ClinicalRecordDto>(await _client.SendAsync(HttpMethod.Get, $"/api/clinical-records/{record.Id}", clinic.Psychologist.AccessToken));
        Assert.Equal(ClinicalText, reread.Content);

        // CA-07: áudio enviado fica criptografado em disco; a reprodução valida autorização.
        var audio = await UploadAudioAsync(clinic.Psychologist, session.Id);
        string storageKey;
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            storageKey = (await db.AudioRecordings.IgnoreQueryFilters([AppDbContext.TenantFilter])
                .Where(a => a.Id == audio.Id).Select(a => a.StorageKey).SingleAsync(Ct)).ToString("N");
        }

        var onDisk = await File.ReadAllBytesAsync(Path.Combine(factory.AudioRootPath, $"{storageKey}.bin"), Ct);
        Assert.DoesNotContain(AudioMarker, Encoding.ASCII.GetString(onDisk), StringComparison.Ordinal);
        var played = await _client.SendAsync(HttpMethod.Get, $"/api/audio/{audio.Id}", clinic.Psychologist.AccessToken);
        Assert.Equal(HttpStatusCode.OK, played.StatusCode);
        Assert.Contains(AudioMarker, Encoding.ASCII.GetString(await played.Content.ReadAsByteArrayAsync(Ct)), StringComparison.Ordinal);

        // CA-08: cobrança, pagamento parcial e quitação.
        var financial = clinic.Financial;
        var charge = await ReadAsync<ChargeDto>(await _client.SendAsync(HttpMethod.Post, "/api/charges", financial.AccessToken,
            body: new { appointmentId = session.Id, dueDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(10)) }), HttpStatusCode.Created);
        Assert.Equal(250m, charge.Amount);
        var partial = await ReadAsync<ChargeDto>(await _client.SendAsync(HttpMethod.Post, $"/api/charges/{charge.Id}/payments", financial.AccessToken,
            body: new { amount = 100m, method = "Pix" }));
        Assert.Equal((ChargeStatus.PartiallyPaid, 150m), (partial.Status, partial.Balance));

        // CA-09: lembrete no modo Demo fica registrado como simulado, com link wa.me para envio manual.
        var reminder = await ReadAsync<WhatsAppMessageDto>(
            await _client.SendAsync(HttpMethod.Post, $"/api/charges/{charge.Id}/send-whatsapp", financial.AccessToken));
        Assert.Equal(WhatsAppMessageStatus.Simulated, reminder.Status);
        Assert.StartsWith("https://wa.me/5511987654321?text=", reminder.WaMeLink, StringComparison.Ordinal);
        Assert.DoesNotContain("ansiedade", reminder.Body, StringComparison.OrdinalIgnoreCase);

        var paid = await ReadAsync<ChargeDto>(await _client.SendAsync(HttpMethod.Post, $"/api/charges/{charge.Id}/payments", financial.AccessToken,
            body: new { amount = 150m, method = "Cash" }));
        Assert.Equal((ChargeStatus.Paid, 0m), (paid.Status, paid.Balance));

        // CA-10: perfis administrativos não acessam conteúdo clínico, nem mesmo o Owner…
        foreach (var admin in new[] { clinic.Owner, clinic.ClinicAdmin, reception, financial })
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await _client.SendAsync(HttpMethod.Get, $"/api/clinical-records/{record.Id}", admin.AccessToken)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await _client.SendAsync(HttpMethod.Get, $"/api/audio/{audio.Id}", admin.AccessToken)).StatusCode);
        }

        // …e outra organização não enxerga nada desta (respostas 404, sem confirmar existência).
        var outsider = await RegisterAsync(_client);
        foreach (var url in new[]
                 {
                     $"/api/patients/{patient.Id}", $"/api/appointments/{session.Id}", $"/api/charges/{charge.Id}",
                     $"/api/clinical-records/{record.Id}", $"/api/audio/{audio.Id}",
                 })
        {
            Assert.Equal(HttpStatusCode.NotFound, (await _client.SendAsync(HttpMethod.Get, url, outsider.AccessToken)).StatusCode);
        }

        // Painel inicial reflete o estado por papel (financeiro só para quem tem papel financeiro).
        var ownerDashboard = await ReadAsync<DashboardSummaryDto>(await _client.SendAsync(HttpMethod.Get, "/api/dashboard/summary", clinic.Owner.AccessToken));
        Assert.Equal(1, ownerDashboard.ActivePatients);
        Assert.NotNull(ownerDashboard.Finance);
        var psychologistDashboard = await ReadAsync<DashboardSummaryDto>(await _client.SendAsync(HttpMethod.Get, "/api/dashboard/summary", clinic.Psychologist.AccessToken));
        Assert.Null(psychologistDashboard.Finance);
        Assert.Equal(0, psychologistDashboard.PendingClinicalDrafts);
    }

    private async Task<AudioRecordingDto> UploadAudioAsync(TestSession session, Guid appointmentId)
    {
        var file = new ByteArrayContent([0x1A, 0x45, 0xDF, 0xA3, .. Encoding.ASCII.GetBytes(AudioMarker), .. new byte[2048]]);
        file.Headers.ContentType = MediaTypeHeaderValue.Parse("audio/webm;codecs=opus");
        using var form = new MultipartFormDataContent
        {
            { file, "file", "sessao.webm" },
            { new StringContent("true"), "consentConfirmed" },
            { new StringContent("30"), "durationSeconds" },
        };
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/appointments/{appointmentId}/audio") { Content = form };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", session.AccessToken);
        return await ReadAsync<AudioRecordingDto>(await _client.SendAsync(request, Ct), HttpStatusCode.Created);
    }
}
