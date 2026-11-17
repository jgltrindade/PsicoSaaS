using PsicoSaaS.Domain.Common;
using PsicoSaaS.Domain.Exceptions;

namespace PsicoSaaS.Domain.Entities;

public enum WhatsAppProvider
{
    Demo = 1,
    MetaCloud = 2,
}

/// <summary>
/// Simulated: modo Demo (nada foi enviado; o usuário abre o link wa.me e envia manualmente).
/// Submitted: aceito pela API oficial do provedor (não significa entregue/lido).
/// Failed: o provedor recusou ou não respondeu.
/// Discarded: lembrete não enviado (simulado ou com falha) descartado por um usuário; fica só no histórico.
/// </summary>
public enum WhatsAppMessageStatus
{
    Simulated = 1,
    Submitted = 2,
    Failed = 3,
    Discarded = 4,
}

public enum WhatsAppMessageKind
{
    ChargeReminder = 1,
}

/// <summary>
/// Registro de mensagem administrativa/financeira. O texto é montado pelo sistema a partir de campos
/// estruturados (nome, data, valores e instruções de pagamento da organização) e nunca inclui
/// informação clínica nem textos livres da cobrança.
/// </summary>
public class WhatsAppMessage : ITenantOwned
{
    public const int PhoneMaxLength = 15;
    public const int BodyMaxLength = 1000;
    public const int ProviderMessageIdMaxLength = 128;
    public const int ErrorMaxLength = 200;

    private WhatsAppMessage()
    {
        ToPhone = string.Empty;
        Body = string.Empty;
    }

    public WhatsAppMessage(
        Guid organizationId,
        Guid patientId,
        Guid? chargeId,
        string toPhone,
        WhatsAppProvider provider,
        WhatsAppMessageKind kind,
        string body,
        Guid createdByUserId,
        DateTime nowUtc)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(toPhone);
        ArgumentException.ThrowIfNullOrWhiteSpace(body);

        Id = Guid.CreateVersion7();
        OrganizationId = organizationId;
        PatientId = patientId;
        ChargeId = chargeId;
        ToPhone = toPhone;
        Provider = provider;
        Kind = kind;
        Body = body;
        CreatedByUserId = createdByUserId;
        CreatedAtUtc = nowUtc;
        Status = WhatsAppMessageStatus.Simulated;
    }

    public Guid Id { get; private set; }

    public Guid OrganizationId { get; private set; }

    public Guid PatientId { get; private set; }

    public Guid? ChargeId { get; private set; }

    /// <summary>Número em formato internacional, só dígitos (ex.: 5511987654321).</summary>
    public string ToPhone { get; private set; }

    public WhatsAppProvider Provider { get; private set; }

    public WhatsAppMessageKind Kind { get; private set; }

    public WhatsAppMessageStatus Status { get; private set; }

    public string Body { get; private set; }

    public string? ProviderMessageId { get; private set; }

    public string? Error { get; private set; }

    public Guid CreatedByUserId { get; private set; }

    public DateTime CreatedAtUtc { get; private set; }

    /// <summary>Preenchido quando o provedor aceita a mensagem (MetaCloud).</summary>
    public DateTime? SentAtUtc { get; private set; }

    public void MarkSimulated() => Status = WhatsAppMessageStatus.Simulated;

    public void MarkSubmitted(string providerMessageId, DateTime nowUtc)
    {
        Status = WhatsAppMessageStatus.Submitted;
        ProviderMessageId = providerMessageId.Length > ProviderMessageIdMaxLength ? providerMessageId[..ProviderMessageIdMaxLength] : providerMessageId;
        SentAtUtc = nowUtc;
    }

    public void MarkFailed(string error)
    {
        Status = WhatsAppMessageStatus.Failed;
        Error = error.Length > ErrorMaxLength ? error[..ErrorMaxLength] : error;
    }

    /// <summary>
    /// Descarta um lembrete que o sistema não enviou (simulado no modo Demo ou com falha). O registro não é
    /// apagado: continua no histórico como descartado. Mensagem aceita pelo provedor já chegou ao paciente.
    /// </summary>
    public void Discard()
    {
        switch (Status)
        {
            case WhatsAppMessageStatus.Discarded:
                throw new BusinessRuleException("whatsapp.already-discarded", "Este lembrete já foi descartado.");
            case WhatsAppMessageStatus.Submitted:
                throw new BusinessRuleException(
                    "whatsapp.discard-submitted",
                    "Este lembrete já foi enviado ao paciente pelo provedor e não pode ser descartado.");
            default:
                Status = WhatsAppMessageStatus.Discarded;
                break;
        }
    }
}
