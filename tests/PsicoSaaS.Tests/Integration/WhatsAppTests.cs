using System.Net;
using System.Net.Http.Json;
using PsicoSaaS.Application.Appointments;
using PsicoSaaS.Application.Common;
using PsicoSaaS.Application.Finance;
using PsicoSaaS.Application.WhatsApp;
using PsicoSaaS.Domain.Entities;
using PsicoSaaS.Tests.Integration.Infrastructure;
using static PsicoSaaS.Tests.Integration.Infrastructure.ApiTestClient;
using static PsicoSaaS.Tests.Integration.Infrastructure.ClinicScenario;

namespace PsicoSaaS.Tests.Integration;

[Collection(MySqlTestGroup.Name)]
public sealed class WhatsAppTests(PsicoSaaSApiFactory factory)
{
    private readonly HttpClient _client = factory.CreateApiClient();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed record Setup(ClinicScenario Clinic, ChargeDto Charge);

    /// <summary>Cobrança de R$ 250,00 cuja descrição contém um termo "sensível" que nunca pode ir para a mensagem.</summary>
    private async Task<Setup> CreateSetupAsync()
    {
        var clinic = await ClinicScenario.CreateAsync(_client);
        var patient = await CreatePatientAsync(_client, clinic.Receptionist, "Helena Duarte Lima", [clinic.Psychologist.Session.User.Id]);
        var appointmentResponse = await _client.SendAsync(HttpMethod.Post, "/api/appointments", clinic.Receptionist.AccessToken, body: new
        {
            patientId = patient.Id,
            professionalUserId = clinic.Psychologist.Session.User.Id,
            startsAt = new DateTimeOffset(2030, 4, 1, 10, 0, 0, TimeSpan.FromHours(-3)),
            durationMinutes = 50,
            modality = "Online",
            price = 250m,
        });
        var appointment = (await appointmentResponse.Content.ReadFromJsonAsync<AppointmentDto>(Json, Ct))!;

        var chargeResponse = await _client.SendAsync(HttpMethod.Post, "/api/charges", clinic.Financial.AccessToken, body: new
        {
            appointmentId = appointment.Id,
            dueDate = "2030-04-05",
            description = "Sessão sobre ansiedade (texto livre que não pode sair)",
        });
        Assert.Equal(HttpStatusCode.Created, chargeResponse.StatusCode);
        return new Setup(clinic, (await chargeResponse.Content.ReadFromJsonAsync<ChargeDto>(Json, Ct))!);
    }

    private async Task<HttpResponseMessage> SendAsync(TestSession session, Guid chargeId) =>
        await _client.SendAsync(HttpMethod.Post, $"/api/charges/{chargeId}/send-whatsapp", session.AccessToken);

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response, HttpStatusCode expected = HttpStatusCode.OK)
    {
        Assert.Equal(expected, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<T>(Json, Ct))!;
    }

    [MySqlFact]
    public async Task Demo_mode_records_simulated_message_with_wa_me_link_and_no_free_text()
    {
        var setup = await CreateSetupAsync();
        await _client.SendAsync(HttpMethod.Put, "/api/organizations/current/settings", setup.Clinic.Owner.AccessToken,
            body: new { name = "Clínica Teste", paymentInstructions = "PIX (fictício): pix@exemplo.test." });

        var message = await ReadAsync<WhatsAppMessageDto>(await SendAsync(setup.Clinic.Financial, setup.Charge.Id));

        Assert.Equal(WhatsAppProvider.Demo, message.Provider);
        Assert.Equal(WhatsAppMessageStatus.Simulated, message.Status);
        Assert.Null(message.SentAtUtc);
        Assert.Null(message.ProviderMessageId);
        Assert.Equal("5511987654321", message.ToPhone);
        Assert.StartsWith("Olá, Helena! Aqui é Clínica Teste.", message.Body, StringComparison.Ordinal);
        Assert.Contains("R$ 250,00", message.Body, StringComparison.Ordinal);
        Assert.Contains("01/04/2030", message.Body, StringComparison.Ordinal);
        Assert.Contains("05/04/2030", message.Body, StringComparison.Ordinal);
        Assert.Contains("PIX (fictício): pix@exemplo.test.", message.Body, StringComparison.Ordinal);
        Assert.DoesNotContain("ansiedade", message.Body, StringComparison.OrdinalIgnoreCase);
        Assert.Equal($"https://wa.me/5511987654321?text={Uri.EscapeDataString(message.Body)}", message.WaMeLink);

        var history = await ReadAsync<PagedResult<WhatsAppMessageDto>>(await _client.SendAsync(HttpMethod.Get,
            $"/api/whatsapp/messages?chargeId={setup.Charge.Id}", setup.Clinic.Financial.AccessToken));
        Assert.Equal(message.Id, Assert.Single(history.Items).Id);
    }

    [MySqlFact]
    public async Task Reminder_reflects_current_balance_and_is_blocked_for_closed_charges()
    {
        var setup = await CreateSetupAsync();
        var financial = setup.Clinic.Financial;
        await _client.SendAsync(HttpMethod.Post, $"/api/charges/{setup.Charge.Id}/payments", financial.AccessToken, body: new { amount = 100m, method = "Pix" });

        var partial = await ReadAsync<WhatsAppMessageDto>(await SendAsync(financial, setup.Charge.Id));
        Assert.Contains("R$ 150,00", partial.Body, StringComparison.Ordinal);

        await _client.SendAsync(HttpMethod.Post, $"/api/charges/{setup.Charge.Id}/payments", financial.AccessToken, body: new { amount = 150m, method = "Pix" });
        var paid = await SendAsync(financial, setup.Charge.Id);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, paid.StatusCode);

        var history = await ReadAsync<PagedResult<WhatsAppMessageDto>>(await _client.SendAsync(HttpMethod.Get,
            $"/api/whatsapp/messages?chargeId={setup.Charge.Id}", financial.AccessToken));
        Assert.Single(history.Items);
    }

    [MySqlFact]
    public async Task Identical_reminder_is_blocked_and_unsent_one_can_be_discarded()
    {
        var setup = await CreateSetupAsync();
        var financial = setup.Clinic.Financial;
        var first = await ReadAsync<WhatsAppMessageDto>(await SendAsync(financial, setup.Charge.Id));

        var duplicate = await SendAsync(financial, setup.Charge.Id);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, duplicate.StatusCode);
        Assert.Contains("whatsapp.reminder-duplicated", await duplicate.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);

        // Recepção não descarta; outro tenant não enxerga a mensagem.
        var otherTenant = await RegisterAsync(_client);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await _client.SendAsync(HttpMethod.Post, $"/api/whatsapp/messages/{first.Id}/discard", setup.Clinic.Receptionist.AccessToken)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await _client.SendAsync(HttpMethod.Post, $"/api/whatsapp/messages/{first.Id}/discard", otherTenant.AccessToken)).StatusCode);

        var discarded = await ReadAsync<WhatsAppMessageDto>(
            await _client.SendAsync(HttpMethod.Post, $"/api/whatsapp/messages/{first.Id}/discard", financial.AccessToken));
        Assert.Equal(WhatsAppMessageStatus.Discarded, discarded.Status);
        Assert.Null(discarded.WaMeLink);

        // Some da cobrança, continua no histórico completo, e um novo lembrete pode ser gerado.
        var active = await ReadAsync<PagedResult<WhatsAppMessageDto>>(await _client.SendAsync(HttpMethod.Get,
            $"/api/whatsapp/messages?chargeId={setup.Charge.Id}", financial.AccessToken));
        Assert.Empty(active.Items);
        var all = await ReadAsync<PagedResult<WhatsAppMessageDto>>(await _client.SendAsync(HttpMethod.Get,
            $"/api/whatsapp/messages?chargeId={setup.Charge.Id}&includeDiscarded=true", financial.AccessToken));
        Assert.Equal(WhatsAppMessageStatus.Discarded, Assert.Single(all.Items).Status);

        var again = await ReadAsync<WhatsAppMessageDto>(await SendAsync(financial, setup.Charge.Id));
        Assert.NotEqual(first.Id, again.Id);
    }

    [MySqlFact]
    public async Task Only_finance_roles_send_or_list_messages_and_other_tenants_get_404()
    {
        var setup = await CreateSetupAsync();
        var otherTenant = await RegisterAsync(_client);

        Assert.Equal(HttpStatusCode.Forbidden, (await SendAsync(setup.Clinic.Receptionist, setup.Charge.Id)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await SendAsync(setup.Clinic.Psychologist, setup.Charge.Id)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await _client.SendAsync(HttpMethod.Get, "/api/whatsapp/messages", setup.Clinic.Receptionist.AccessToken)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await SendAsync(otherTenant, setup.Charge.Id)).StatusCode);

        await SendAsync(setup.Clinic.Owner, setup.Charge.Id);
        var otherHistory = await ReadAsync<PagedResult<WhatsAppMessageDto>>(await _client.SendAsync(HttpMethod.Get, "/api/whatsapp/messages", otherTenant.AccessToken));
        Assert.Empty(otherHistory.Items);
    }

    [MySqlFact]
    public async Task Organization_settings_are_readable_by_members_and_editable_by_owner_or_admin()
    {
        var setup = await CreateSetupAsync();

        var asReceptionist = await ReadAsync<OrganizationSettingsDto>(await _client.SendAsync(HttpMethod.Get, "/api/organizations/current/settings", setup.Clinic.Receptionist.AccessToken));
        Assert.False(asReceptionist.CanEdit);
        Assert.Equal(WhatsAppProvider.Demo, asReceptionist.WhatsAppProvider);

        Assert.Equal(HttpStatusCode.Forbidden, (await _client.SendAsync(HttpMethod.Put, "/api/organizations/current/settings", setup.Clinic.Receptionist.AccessToken,
            body: new { name = "Tentativa", paymentInstructions = "x" })).StatusCode);

        var updated = await ReadAsync<OrganizationSettingsDto>(await _client.SendAsync(HttpMethod.Put, "/api/organizations/current/settings", setup.Clinic.ClinicAdmin.AccessToken,
            body: new { name = "Clínica Renomeada", paymentInstructions = "  Link de pagamento: https://pagamento.exemplo.test  " }));
        Assert.True(updated.CanEdit);
        Assert.Equal("Clínica Renomeada", updated.Name);
        Assert.Equal("Link de pagamento: https://pagamento.exemplo.test", updated.PaymentInstructions);

        var invalid = await _client.SendAsync(HttpMethod.Put, "/api/organizations/current/settings", setup.Clinic.Owner.AccessToken,
            body: new { name = "", paymentInstructions = new string('x', 301) });
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
    }
}
