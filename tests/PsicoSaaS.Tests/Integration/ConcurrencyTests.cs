using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MySql.Data.MySqlClient;
using PsicoSaaS.Application.Appointments;
using PsicoSaaS.Application.Finance;
using PsicoSaaS.Domain.Entities;
using PsicoSaaS.Infrastructure.Auth;
using PsicoSaaS.Infrastructure.Persistence;
using PsicoSaaS.Tests.Integration.Infrastructure;
using static PsicoSaaS.Tests.Integration.Infrastructure.ApiTestClient;
using static PsicoSaaS.Tests.Integration.Infrastructure.ClinicScenario;

namespace PsicoSaaS.Tests.Integration;

/// <summary>
/// Achado M5: requisições simultâneas reais contra a API (TestServer atende em paralelo) e garantias
/// do próprio banco, independentes da aplicação.
/// </summary>
[Collection(MySqlTestGroup.Name)]
public sealed class ConcurrencyTests(PsicoSaaSApiFactory factory)
{
    private const int Parallelism = 8;

    private readonly HttpClient _client = factory.CreateApiClient();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>Dispara as requisições juntas (todas aguardam a largada) e devolve as respostas.</summary>
    private static async Task<HttpResponseMessage[]> InParallelAsync(int count, Func<Task<HttpResponseMessage>> send)
    {
        using var start = new ManualResetEventSlim(false);
        var tasks = Enumerable.Range(0, count)
            .Select(_ => Task.Run(async () =>
            {
                start.Wait(Ct);
                return await send();
            }, Ct))
            .ToList();
        start.Set();
        return await Task.WhenAll(tasks);
    }

    private async Task<(ClinicScenario Clinic, AppointmentDto Appointment)> AppointmentAsync()
    {
        var clinic = await ClinicScenario.CreateAsync(_client);
        var psychologistId = clinic.Psychologist.Session.User.Id;
        var patient = await CreatePatientAsync(_client, clinic.Receptionist, "Paciente Concorrência", [psychologistId]);
        var response = await _client.SendAsync(HttpMethod.Post, "/api/appointments", clinic.Receptionist.AccessToken, body: new
        {
            patientId = patient.Id,
            professionalUserId = psychologistId,
            startsAt = DateTimeOffset.UtcNow.AddDays(3),
            durationMinutes = 50,
            modality = "Online",
            price = 250m,
        });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (clinic, (await response.Content.ReadFromJsonAsync<AppointmentDto>(Json, Ct))!);
    }

    [MySqlFact]
    public async Task Parallel_charge_creation_produces_exactly_one_active_charge()
    {
        var (clinic, appointment) = await AppointmentAsync();

        var responses = await InParallelAsync(Parallelism, () =>
            _client.SendAsync(HttpMethod.Post, "/api/charges", clinic.Financial.AccessToken, body: new { appointmentId = appointment.Id }));

        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Created);
        Assert.All(responses.Where(r => r.StatusCode != HttpStatusCode.Created),
            r => Assert.Equal(HttpStatusCode.UnprocessableEntity, r.StatusCode));

        await using var scope = factory.Services.CreateAsyncScope();
        var active = await scope.ServiceProvider.GetRequiredService<AppDbContext>().Charges
            .IgnoreQueryFilters([AppDbContext.TenantFilter])
            .CountAsync(c => c.AppointmentId == appointment.Id && c.Status != ChargeStatus.Cancelled, Ct);
        Assert.Equal(1, active);
    }

    [MySqlFact]
    public async Task Database_rejects_a_second_active_charge_even_outside_the_application()
    {
        var (clinic, appointment) = await AppointmentAsync();
        var charge = (await (await _client.SendAsync(HttpMethod.Post, "/api/charges", clinic.Financial.AccessToken,
            body: new { appointmentId = appointment.Id })).Content.ReadFromJsonAsync<ChargeDto>(Json, Ct))!;

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>().Database;
        Task<int> CopyWithStatus(string status) => db.ExecuteSqlAsync(
            $"""
             INSERT INTO Charges (Id, OrganizationId, AppointmentId, PatientId, Amount, PaidAmount, DueDate, Description, Status, CreatedByUserId, CreatedAtUtc, UpdatedAtUtc)
             SELECT {Guid.NewGuid().ToString()}, OrganizationId, AppointmentId, PatientId, Amount, 0, DueDate, Description, {status}, CreatedByUserId, CreatedAtUtc, UpdatedAtUtc
             FROM Charges WHERE Id = {charge.Id.ToString()}
             """, Ct);

        var error = await Assert.ThrowsAsync<MySqlException>(() => CopyWithStatus("Pending"));
        Assert.Equal(1062, error.Number);

        // Cobranças canceladas não contam: o histórico pode ter várias.
        Assert.Equal(1, await CopyWithStatus("Cancelled"));
        Assert.Equal(1, await CopyWithStatus("Cancelled"));
    }

    [MySqlFact]
    public async Task Parallel_payments_never_exceed_the_charge_amount()
    {
        var (clinic, appointment) = await AppointmentAsync();
        var charge = (await (await _client.SendAsync(HttpMethod.Post, "/api/charges", clinic.Financial.AccessToken,
            body: new { appointmentId = appointment.Id })).Content.ReadFromJsonAsync<ChargeDto>(Json, Ct))!;

        var responses = await InParallelAsync(Parallelism, () =>
            _client.SendAsync(HttpMethod.Post, $"/api/charges/{charge.Id}/payments", clinic.Financial.AccessToken, body: new { amount = 100m, method = "Pix" }));

        var accepted = responses.Count(r => r.StatusCode == HttpStatusCode.OK);
        Assert.InRange(accepted, 1, 2);
        Assert.All(responses.Where(r => r.StatusCode != HttpStatusCode.OK),
            r => Assert.Contains(r.StatusCode, new[] { HttpStatusCode.Conflict, HttpStatusCode.UnprocessableEntity }));

        var after = (await (await _client.SendAsync(HttpMethod.Get, $"/api/charges/{charge.Id}", clinic.Financial.AccessToken))
            .Content.ReadFromJsonAsync<ChargeDto>(Json, Ct))!;
        Assert.Equal(accepted * 100m, after.PaidAmount);
        Assert.Equal(accepted, after.Payments.Count);
        Assert.True(after.PaidAmount <= after.Amount);
    }

    [MySqlFact]
    public async Task Parallel_refresh_with_the_same_token_rotates_it_only_once()
    {
        var session = await RegisterAsync(_client);

        var responses = await InParallelAsync(Parallelism, () =>
            _client.SendAsync(HttpMethod.Post, "/api/auth/refresh", refreshCookie: session.RefreshCookie));

        var winner = Assert.Single(responses, r => r.StatusCode == HttpStatusCode.OK);
        Assert.All(responses.Where(r => r != winner), r =>
        {
            Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
            Assert.Null(GetRefreshSetCookie(r)); // perdedores não apagam o cookie do vencedor
        });

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var family = await db.RefreshTokens.Where(t => t.TokenHash == TokenService.HashRefreshToken(session.RefreshCookie!))
                .Select(t => t.FamilyId).SingleAsync(Ct);
            Assert.Equal(1, await db.RefreshTokens.CountAsync(t => t.FamilyId == family && t.RevokedAtUtc == null, Ct));
        }

        // A sessão continua válida: o token do vencedor renova normalmente.
        var next = await _client.SendAsync(HttpMethod.Post, "/api/auth/refresh", refreshCookie: ExtractRefreshCookie(winner));
        Assert.Equal(HttpStatusCode.OK, next.StatusCode);
    }
}
