using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using PsicoSaaS.Application.WhatsApp;
using PsicoSaaS.Domain.Entities;
using PsicoSaaS.Infrastructure.WhatsApp;

namespace PsicoSaaS.Tests.Unit;

public sealed class ChargeMessageComposerTests
{
    private static ChargeMessageData Data(string? instructions = "PIX: pix@exemplo.test.") =>
        new("Camila Rocha Souza", "Clínica Bem-Estar", new DateOnly(2026, 11, 17), 1250.5m, new DateOnly(2026, 11, 20), instructions);

    [Fact]
    public void Message_uses_only_administrative_fields_in_portuguese()
    {
        var (body, parameters) = ChargeMessageComposer.Compose(Data());

        Assert.StartsWith("Olá, Camila! Aqui é Clínica Bem-Estar.", body, StringComparison.Ordinal);
        Assert.Contains("consulta de 17/11/2026", body, StringComparison.Ordinal);
        Assert.Contains("R$ 1.250,50", body, StringComparison.Ordinal);
        Assert.Contains("vencimento em 20/11/2026", body, StringComparison.Ordinal);
        Assert.Contains("PIX: pix@exemplo.test.", body, StringComparison.Ordinal);
        Assert.DoesNotContain("Souza", body, StringComparison.Ordinal);
        Assert.Equal(6, parameters.Count);
        Assert.Equal("Camila", parameters[0]);
    }

    [Fact]
    public void Without_payment_instructions_a_neutral_sentence_is_used()
    {
        var (body, _) = ChargeMessageComposer.Compose(Data(instructions: null));

        Assert.Contains("Para combinar a forma de pagamento, responda esta mensagem.", body, StringComparison.Ordinal);
    }

    [Fact]
    public void Phone_is_converted_to_international_format_and_link_is_encoded()
    {
        Assert.Equal("5511987654321", ChargeMessageComposer.ToInternationalPhone("11987654321"));
        Assert.Equal("552134567890", ChargeMessageComposer.ToInternationalPhone("2134567890"));
        Assert.Equal("5511987654321", ChargeMessageComposer.ToInternationalPhone("5511987654321"));

        var link = ChargeMessageComposer.WaMeLink("5511987654321", "Olá, Ana! R$ 10,00 & PIX");
        Assert.Equal("https://wa.me/5511987654321?text=Ol%C3%A1%2C%20Ana%21%20R%24%2010%2C00%20%26%20PIX", link);
    }
}

public sealed class WhatsAppGatewayTests
{
    private static readonly WhatsAppOutgoingMessage Message = new("5511987654321", "corpo", ["Camila", "Clínica", "17/11/2026", "R$ 250,00", "20/11/2026", "PIX"]);

    private static IOptions<WhatsAppOptions> MetaOptions() => Options.Create(new WhatsAppOptions
    {
        Provider = WhatsAppProvider.MetaCloud,
        MetaCloud = new MetaCloudOptions
        {
            BaseUrl = "https://graph.exemplo.test",
            ApiVersion = "vTESTE",
            PhoneNumberId = "123456",
            AccessToken = "token-de-teste",
            TemplateName = "lembrete_pagamento",
            Language = "pt_BR",
        },
    });

    [Fact]
    public async Task Demo_gateway_simulates_without_network()
    {
        var result = await new DemoWhatsAppGateway().SendAsync(Message, TestContext.Current.CancellationToken);

        Assert.Equal(WhatsAppMessageStatus.Simulated, result.Status);
        Assert.Null(result.ProviderMessageId);
    }

    [Fact]
    public async Task Meta_gateway_sends_template_to_official_api_and_returns_submitted()
    {
        var handler = new FakeHandler(HttpStatusCode.OK, """{"messages":[{"id":"wamid.TESTE123"}]}""");
        var gateway = new MetaWhatsAppCloudGateway(new HttpClient(handler), MetaOptions(), NullLogger<MetaWhatsAppCloudGateway>.Instance);

        var result = await gateway.SendAsync(Message, TestContext.Current.CancellationToken);

        Assert.Equal(WhatsAppMessageStatus.Submitted, result.Status);
        Assert.Equal("wamid.TESTE123", result.ProviderMessageId);

        var request = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal("https://graph.exemplo.test/vTESTE/123456/messages", request.Uri);
        Assert.Equal("Bearer token-de-teste", request.Authorization);

        using var json = JsonDocument.Parse(request.Body);
        var root = json.RootElement;
        Assert.Equal("whatsapp", root.GetProperty("messaging_product").GetString());
        Assert.Equal("5511987654321", root.GetProperty("to").GetString());
        Assert.Equal("template", root.GetProperty("type").GetString());
        Assert.Equal("lembrete_pagamento", root.GetProperty("template").GetProperty("name").GetString());
        Assert.Equal("pt_BR", root.GetProperty("template").GetProperty("language").GetProperty("code").GetString());
        var parameters = root.GetProperty("template").GetProperty("components")[0].GetProperty("parameters");
        Assert.Equal(6, parameters.GetArrayLength());
        Assert.Equal("Camila", parameters[0].GetProperty("text").GetString());
    }

    [Fact]
    public async Task Meta_gateway_reports_failure_when_provider_rejects()
    {
        var gateway = new MetaWhatsAppCloudGateway(
            new HttpClient(new FakeHandler(HttpStatusCode.BadRequest, """{"error":{"message":"invalid"}}""")),
            MetaOptions(),
            NullLogger<MetaWhatsAppCloudGateway>.Instance);

        var result = await gateway.SendAsync(Message, TestContext.Current.CancellationToken);

        Assert.Equal(WhatsAppMessageStatus.Failed, result.Status);
        Assert.Contains("HTTP 400", result.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Meta_gateway_reports_failure_when_provider_is_unreachable()
    {
        var gateway = new MetaWhatsAppCloudGateway(new HttpClient(new FakeHandler(throwException: true)), MetaOptions(), NullLogger<MetaWhatsAppCloudGateway>.Instance);

        var result = await gateway.SendAsync(Message, TestContext.Current.CancellationToken);

        Assert.Equal(WhatsAppMessageStatus.Failed, result.Status);
    }

    [Fact]
    public void Meta_cloud_requires_complete_credentials_otherwise_demo_is_used()
    {
        var options = MetaOptions().Value;
        Assert.True(options.UseMetaCloud);

        options.MetaCloud.AccessToken = string.Empty;
        Assert.False(options.UseMetaCloud);

        Assert.False(new WhatsAppOptions().UseMetaCloud);
    }

    private sealed record CapturedRequest(HttpMethod Method, string Uri, string? Authorization, string Body);

    private sealed class FakeHandler(HttpStatusCode status = HttpStatusCode.OK, string responseBody = "{}", bool throwException = false) : HttpMessageHandler
    {
        public List<CapturedRequest> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (throwException)
            {
                throw new HttpRequestException("rede indisponível");
            }

            var body = request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken);
            Requests.Add(new CapturedRequest(request.Method, request.RequestUri!.ToString(), request.Headers.Authorization?.ToString(), body));
            return new HttpResponseMessage(status) { Content = new StringContent(responseBody, Encoding.UTF8, "application/json") };
        }
    }
}

public sealed class WhatsAppMessageDiscardTests
{
    private static WhatsAppMessage NewMessage() => new(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "5511987654321",
        WhatsAppProvider.Demo, WhatsAppMessageKind.ChargeReminder, "Olá!", Guid.NewGuid(), DateTime.UtcNow);

    [Fact]
    public void Simulated_or_failed_reminders_can_be_discarded_once()
    {
        var simulated = NewMessage();
        simulated.Discard();
        Assert.Equal(WhatsAppMessageStatus.Discarded, simulated.Status);
        Assert.Equal("whatsapp.already-discarded", Assert.Throws<PsicoSaaS.Domain.Exceptions.BusinessRuleException>(simulated.Discard).Code);

        var failed = NewMessage();
        failed.MarkFailed("Indisponível");
        failed.Discard();
        Assert.Equal(WhatsAppMessageStatus.Discarded, failed.Status);
    }

    [Fact]
    public void Reminder_accepted_by_the_provider_cannot_be_discarded()
    {
        var submitted = NewMessage();
        submitted.MarkSubmitted("wamid.1", DateTime.UtcNow);

        Assert.Equal("whatsapp.discard-submitted", Assert.Throws<PsicoSaaS.Domain.Exceptions.BusinessRuleException>(submitted.Discard).Code);
        Assert.Equal(WhatsAppMessageStatus.Submitted, submitted.Status);
    }
}
