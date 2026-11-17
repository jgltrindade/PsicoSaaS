using System.ComponentModel.DataAnnotations;
using System.Globalization;
using PsicoSaaS.Application.Common;
using PsicoSaaS.Domain.Entities;

namespace PsicoSaaS.Application.WhatsApp;

/// <summary>Mensagem pronta para envio. TemplateParameters alimentam o modelo aprovado na Meta.</summary>
public sealed record WhatsAppOutgoingMessage(string ToPhone, string Body, IReadOnlyList<string> TemplateParameters);

public sealed record WhatsAppSendResult(WhatsAppMessageStatus Status, string? ProviderMessageId, string? Error);

/// <summary>
/// Gateway de WhatsApp substituível. Demo (padrão) não faz nenhuma chamada de rede; MetaCloud usa a
/// API oficial com credenciais de variáveis de ambiente/User Secrets. Automação do WhatsApp Web,
/// Selenium ou APIs não oficiais não são suportadas.
/// </summary>
public interface IWhatsAppGateway
{
    WhatsAppProvider Provider { get; }

    Task<WhatsAppSendResult> SendAsync(WhatsAppOutgoingMessage message, CancellationToken cancellationToken);
}

/// <summary>Dados estruturados da mensagem de cobrança (nenhum campo de texto livre da cobrança).</summary>
public sealed record ChargeMessageData(
    string PatientFullName,
    string OrganizationName,
    DateOnly AppointmentDate,
    decimal Balance,
    DateOnly DueDate,
    string? PaymentInstructions);

/// <summary>
/// Monta a mensagem de cobrança. Usa apenas campos administrativos: primeiro nome, organização,
/// data da consulta, saldo, vencimento e instruções de pagamento da organização. A descrição da
/// cobrança (texto livre) não entra, para não vazar acidentalmente informação clínica.
/// </summary>
public static class ChargeMessageComposer
{
    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    public static (string Body, IReadOnlyList<string> TemplateParameters) Compose(ChargeMessageData data)
    {
        ArgumentNullException.ThrowIfNull(data);
        var firstName = data.PatientFullName.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries)[0];
        var appointmentDate = data.AppointmentDate.ToString("dd/MM/yyyy", PtBr);
        var dueDate = data.DueDate.ToString("dd/MM/yyyy", PtBr);
        var amount = data.Balance.ToString("C", PtBr);
        var instructions = string.IsNullOrWhiteSpace(data.PaymentInstructions)
            ? "Para combinar a forma de pagamento, responda esta mensagem."
            : data.PaymentInstructions.Trim();

        var body =
            $"Olá, {firstName}! Aqui é {data.OrganizationName}. " +
            $"Este é um lembrete de pagamento referente à consulta de {appointmentDate}: " +
            $"valor em aberto de {amount}, com vencimento em {dueDate}. " +
            $"{instructions} Obrigado!";

        return (body, [firstName, data.OrganizationName, appointmentDate, amount, dueDate, instructions]);
    }

    /// <summary>Número internacional (55 + DDD + número) a partir do telefone nacional armazenado.</summary>
    public static string ToInternationalPhone(string nationalPhone) =>
        nationalPhone.StartsWith("55", StringComparison.Ordinal) && nationalPhone.Length > 11 ? nationalPhone : "55" + nationalPhone;

    /// <summary>Link de abertura manual: https://wa.me/{numero}?text={mensagem codificada}.</summary>
    public static string WaMeLink(string internationalPhone, string body) =>
        $"https://wa.me/{internationalPhone}?text={Uri.EscapeDataString(body)}";
}

public sealed record WhatsAppMessageDto(
    Guid Id,
    Guid PatientId,
    string PatientName,
    Guid? ChargeId,
    string ToPhone,
    WhatsAppProvider Provider,
    WhatsAppMessageKind Kind,
    WhatsAppMessageStatus Status,
    string Body,
    string? WaMeLink,
    string? ProviderMessageId,
    string? Error,
    string CreatedByName,
    DateTime CreatedAtUtc,
    DateTime? SentAtUtc);

public sealed class WhatsAppMessageQuery
{
    public Guid? ChargeId { get; init; }

    public Guid? PatientId { get; init; }

    /// <summary>Inclui lembretes descartados (histórico completo). Padrão: só os ativos.</summary>
    public bool IncludeDiscarded { get; init; }

    public int? Page { get; init; }

    public int? PageSize { get; init; }
}

public interface IWhatsAppService
{
    /// <summary>Provedor efetivo (visível na interface: Demo/Simulated ou MetaCloud/Submitted).</summary>
    WhatsAppProvider ActiveProvider { get; }

    Task<WhatsAppMessageDto> SendChargeReminderAsync(Guid chargeId, CancellationToken cancellationToken);

    /// <summary>Descarta um lembrete não enviado pelo sistema (simulado ou com falha); fica no histórico.</summary>
    Task<WhatsAppMessageDto> DiscardAsync(Guid messageId, CancellationToken cancellationToken);

    Task<PagedResult<WhatsAppMessageDto>> ListAsync(WhatsAppMessageQuery query, CancellationToken cancellationToken);
}

public sealed record OrganizationSettingsDto(
    Guid Id,
    string Name,
    Domain.Enums.OrganizationType Type,
    string? PaymentInstructions,
    WhatsAppProvider WhatsAppProvider,
    bool AllowsOverlappingAppointments,
    bool CanEdit);

public sealed class UpdateOrganizationSettingsRequest
{
    [Required(ErrorMessage = "Informe o nome da organização.")]
    [StringLength(Organization.NameMaxLength, MinimumLength = 2, ErrorMessage = "O nome deve ter entre {2} e {1} caracteres.")]
    public string Name { get; init; } = string.Empty;

    [StringLength(Organization.PaymentInstructionsMaxLength, ErrorMessage = "As instruções devem ter no máximo {1} caracteres.")]
    public string? PaymentInstructions { get; init; }
}

public interface IOrganizationSettingsService
{
    Task<OrganizationSettingsDto> GetAsync(CancellationToken cancellationToken);

    Task<OrganizationSettingsDto> UpdateAsync(UpdateOrganizationSettingsRequest request, CancellationToken cancellationToken);
}
