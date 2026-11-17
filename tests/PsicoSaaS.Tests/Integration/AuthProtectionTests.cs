using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.WebUtilities;
using PsicoSaaS.Infrastructure.Auth;
using PsicoSaaS.Tests.Integration.Infrastructure;
using static PsicoSaaS.Tests.Integration.Infrastructure.ApiTestClient;

namespace PsicoSaaS.Tests.Integration;

/// <summary>Achado M2: login sem enumeração de e-mails e sem bloqueio provocado por terceiros.</summary>
[Collection(MySqlTestGroup.Name)]
public sealed class AuthProtectionTests(PsicoSaaSApiFactory factory)
{
    private const string WrongPassword = "SenhaErrada123";

    private readonly HttpClient _client = factory.CreateApiClient();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private async Task<HttpResponseMessage> LoginFromAsync(string ip, string email, string password)
    {
        using var request = Request(HttpMethod.Post, "/api/auth/login", body: new { email, password });
        request.Headers.Add(TestClientAddressStartupFilter.Header, ip);
        return await _client.SendAsync(request, Ct);
    }

    private static async Task<(HttpStatusCode Status, string? Detail)> OutcomeAsync(HttpResponseMessage response)
    {
        var problem = response.StatusCode == HttpStatusCode.OK ? null : await response.Content.ReadFromJsonAsync<ProblemDetails>(Json, Ct);
        return (response.StatusCode, problem?.Detail);
    }

    [MySqlFact]
    public async Task Unknown_email_wrong_password_and_blocked_source_look_the_same()
    {
        var email = UniqueEmail("enum");
        await RegisterAsync(_client, email: email);

        var unknown = await OutcomeAsync(await LoginFromAsync("10.1.0.1", UniqueEmail("ninguem"), WrongPassword));
        var wrong = await OutcomeAsync(await LoginFromAsync("10.1.0.1", email, WrongPassword));
        for (var i = 0; i < 5; i++)
        {
            await LoginFromAsync("10.1.0.2", email, WrongPassword);
        }

        var blocked = await OutcomeAsync(await LoginFromAsync("10.1.0.2", email, TestPassword));

        var expected = (HttpStatusCode.Unauthorized, AuthService.InvalidCredentialsMessage);
        Assert.Equal(expected, unknown);
        Assert.Equal(expected, wrong);
        Assert.Equal(expected, blocked);
    }

    [MySqlFact]
    public async Task Unknown_email_costs_about_the_same_as_a_wrong_password()
    {
        var email = UniqueEmail("tempo");
        await RegisterAsync(_client, email: email);
        await LoginFromAsync("10.2.0.9", UniqueEmail("aquecimento"), WrongPassword); // aquece o hash fictício

        var unknown = new List<double>();
        var known = new List<double>();
        for (var i = 0; i < 4; i++)
        {
            // Origens diferentes para não atingir o limite por origem durante a medição.
            unknown.Add(await MeasureAsync(() => LoginFromAsync($"10.2.1.{i}", UniqueEmail("ninguem"), WrongPassword)));
            known.Add(await MeasureAsync(() => LoginFromAsync($"10.2.2.{i}", email, WrongPassword)));
        }

        // Antes da correção, e-mail inexistente respondia ~5x mais rápido (sem cálculo de hash).
        Assert.True(Median(unknown) >= Median(known) * 0.5, $"inexistente {Median(unknown):F0} ms vs existente {Median(known):F0} ms");
    }

    [MySqlFact]
    public async Task Third_party_failures_do_not_lock_the_account_owner_out()
    {
        var email = UniqueEmail("terceiro");
        await RegisterAsync(_client, email: email);

        for (var i = 0; i < 5; i++)
        {
            Assert.Equal(HttpStatusCode.Unauthorized, (await LoginFromAsync("10.3.0.66", email, WrongPassword)).StatusCode);
        }

        // A origem que errou fica bloqueada (até com a senha certa)…
        Assert.Equal(HttpStatusCode.Unauthorized, (await LoginFromAsync("10.3.0.66", email, TestPassword)).StatusCode);
        // …mas a pessoa dona da conta entra normalmente de outra origem.
        Assert.Equal(HttpStatusCode.OK, (await LoginFromAsync("10.3.0.1", email, TestPassword)).StatusCode);
    }

    [MySqlFact]
    public async Task Successful_login_resets_the_counter_of_its_own_source()
    {
        var email = UniqueEmail("zera");
        await RegisterAsync(_client, email: email);

        for (var round = 0; round < 2; round++)
        {
            for (var i = 0; i < 4; i++)
            {
                await LoginFromAsync("10.4.0.1", email, WrongPassword);
            }

            Assert.Equal(HttpStatusCode.OK, (await LoginFromAsync("10.4.0.1", email, TestPassword)).StatusCode);
        }
    }

    [MySqlFact]
    public async Task Distributed_attack_triggers_account_backstop_which_password_reset_clears()
    {
        var email = UniqueEmail("distribuido");
        await RegisterAsync(_client, email: email);

        for (var source = 0; source < 4; source++)
        {
            for (var i = 0; i < 5; i++)
            {
                await LoginFromAsync($"10.5.{source}.1", email, WrongPassword);
            }
        }

        // 20 falhas somadas: a conta fica protegida contra novas tentativas por alguns minutos.
        Assert.Equal(HttpStatusCode.Unauthorized, (await LoginFromAsync("10.5.9.9", email, TestPassword)).StatusCode);

        // A pessoa dona do e-mail se libera redefinindo a senha.
        await _client.SendAsync(HttpMethod.Post, "/api/auth/forgot-password", body: new { email });
        var query = QueryHelpers.ParseQuery(factory.Emails.LatestLink(email, "/redefinir-senha").Query);
        await _client.SendAsync(HttpMethod.Post, "/api/auth/reset-password",
            body: new { userId = query["uid"].ToString(), token = query["token"].ToString(), newPassword = "SenhaNova2027" });

        Assert.Equal(HttpStatusCode.OK, (await LoginFromAsync("10.5.9.9", email, "SenhaNova2027")).StatusCode);
    }

    private static async Task<double> MeasureAsync(Func<Task<HttpResponseMessage>> action)
    {
        var watch = Stopwatch.StartNew();
        (await action()).Dispose();
        return watch.Elapsed.TotalMilliseconds;
    }

    private static double Median(List<double> values)
    {
        var sorted = values.Order().ToList();
        return (sorted[sorted.Count / 2] + sorted[(sorted.Count - 1) / 2]) / 2;
    }
}
