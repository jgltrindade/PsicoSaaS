using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PsicoSaaS.Application.WhatsApp;
using PsicoSaaS.Domain.Entities;

namespace PsicoSaaS.Infrastructure.WhatsApp;

public sealed class WhatsAppOptions
{
    public const string SectionName = "WhatsApp";

    /// <summary>"Demo" (padrão) ou "MetaCloud".</summary>
    public WhatsAppProvider Provider { get; set; } = WhatsAppProvider.Demo;

    public MetaCloudOptions MetaCloud { get; set; } = new();

    /// <summary>MetaCloud só é ativado com todas as credenciais; caso contrário, permanece em Demo.</summary>
    public bool UseMetaCloud =>
        Provider == WhatsAppProvider.MetaCloud
        && !string.IsNullOrWhiteSpace(MetaCloud.BaseUrl)
        && !string.IsNullOrWhiteSpace(MetaCloud.ApiVersion)
        && !string.IsNullOrWhiteSpace(MetaCloud.PhoneNumberId)
        && !string.IsNullOrWhiteSpace(MetaCloud.AccessToken)
        && !string.IsNullOrWhiteSpace(MetaCloud.TemplateName);
}

/// <summary>
/// Configuração da WhatsApp Cloud API oficial. A versão da Graph API não é fixada no código: deve ser
/// confirmada na documentação da Meta no momento da integração. O token vem só de variável de
/// ambiente/User Secrets (WhatsApp__MetaCloud__AccessToken).
/// </summary>
public sealed class MetaCloudOptions
{
    public string BaseUrl { get; set; } = "https://graph.facebook.com";

    public string ApiVersion { get; set; } = string.Empty;

    public string PhoneNumberId { get; set; } = string.Empty;

    public string AccessToken { get; set; } = string.Empty;

    /// <summary>Modelo aprovado na Meta com 6 parâmetros de corpo (ver ChargeMessageComposer).</summary>
    public string TemplateName { get; set; } = string.Empty;

    public string Language { get; set; } = "pt_BR";
}

/// <summary>Modo de demonstração: não faz chamada de rede; a mensagem fica como Simulated.</summary>
public sealed class DemoWhatsAppGateway : IWhatsAppGateway
{
    public WhatsAppProvider Provider => WhatsAppProvider.Demo;

    public Task<WhatsAppSendResult> SendAsync(WhatsAppOutgoingMessage message, CancellationToken cancellationToken) =>
        Task.FromResult(new WhatsAppSendResult(WhatsAppMessageStatus.Simulated, null, null));
}

/// <summary>
/// Adaptador da WhatsApp Cloud API (Meta) usando mensagem de modelo (template) aprovado.
/// "Submitted" significa aceito pela API, não entregue ou lido. Logs não incluem telefone,
/// conteúdo nem token.
/// </summary>
public sealed partial class MetaWhatsAppCloudGateway(HttpClient httpClient, IOptions<WhatsAppOptions> options, ILogger<MetaWhatsAppCloudGateway> logger)
    : IWhatsAppGateway
{
    public WhatsAppProvider Provider => WhatsAppProvider.MetaCloud;

    public async Task<WhatsAppSendResult> SendAsync(WhatsAppOutgoingMessage message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);
        var meta = options.Value.MetaCloud;
        var url = $"{meta.BaseUrl.TrimEnd('/')}/{meta.ApiVersion}/{meta.PhoneNumberId}/messages";

        var payload = new MetaTemplateMessage(
            "whatsapp",
            message.ToPhone,
            "template",
            new MetaTemplate(
                meta.TemplateName,
                new MetaLanguage(meta.Language),
                [new MetaComponent("body", message.TemplateParameters.Select(p => new MetaParameter("text", p)).ToList())]));

        using var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = JsonContent.Create(payload) };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", meta.AccessToken);

        try
        {
            using var response = await httpClient.SendAsync(request, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                LogProviderRejected(logger, (int)response.StatusCode);
                return new WhatsAppSendResult(WhatsAppMessageStatus.Failed, null, $"Provedor recusou a mensagem (HTTP {(int)response.StatusCode}).");
            }

            var body = await response.Content.ReadFromJsonAsync<MetaSendResponse>(cancellationToken);
            var id = body?.Messages is { Count: > 0 } messages ? messages[0].Id : null;
            return id is null
                ? new WhatsAppSendResult(WhatsAppMessageStatus.Failed, null, "Resposta do provedor sem identificador da mensagem.")
                : new WhatsAppSendResult(WhatsAppMessageStatus.Submitted, id, null);
        }
        catch (HttpRequestException)
        {
            LogProviderUnavailable(logger);
            return new WhatsAppSendResult(WhatsAppMessageStatus.Failed, null, "Não foi possível contatar o provedor de WhatsApp.");
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            LogProviderUnavailable(logger);
            return new WhatsAppSendResult(WhatsAppMessageStatus.Failed, null, "Tempo esgotado ao contatar o provedor de WhatsApp.");
        }
    }

    [LoggerMessage(EventId = 6001, Level = LogLevel.Warning, Message = "WhatsApp Cloud API recusou a mensagem (HTTP {StatusCode}).")]
    private static partial void LogProviderRejected(ILogger logger, int statusCode);

    [LoggerMessage(EventId = 6002, Level = LogLevel.Warning, Message = "WhatsApp Cloud API indisponível.")]
    private static partial void LogProviderUnavailable(ILogger logger);

    private sealed record MetaTemplateMessage(
        [property: JsonPropertyName("messaging_product")] string MessagingProduct,
        [property: JsonPropertyName("to")] string To,
        [property: JsonPropertyName("type")] string Type,
        [property: JsonPropertyName("template")] MetaTemplate Template);

    private sealed record MetaTemplate(
        [property: JsonPropertyName("name")] string Name,
        [property: JsonPropertyName("language")] MetaLanguage Language,
        [property: JsonPropertyName("components")] IReadOnlyList<MetaComponent> Components);

    private sealed record MetaLanguage([property: JsonPropertyName("code")] string Code);

    private sealed record MetaComponent(
        [property: JsonPropertyName("type")] string Type,
        [property: JsonPropertyName("parameters")] IReadOnlyList<MetaParameter> Parameters);

    private sealed record MetaParameter(
        [property: JsonPropertyName("type")] string Type,
        [property: JsonPropertyName("text")] string Text);

    private sealed record MetaSendResponse([property: JsonPropertyName("messages")] IReadOnlyList<MetaMessageId>? Messages);

    private sealed record MetaMessageId([property: JsonPropertyName("id")] string Id);
}
