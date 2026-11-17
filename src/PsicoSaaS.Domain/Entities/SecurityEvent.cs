namespace PsicoSaaS.Domain.Entities;

/// <summary>
/// Evento de segurança (autenticação, sessões, acesso negado). Diferente de <see cref="AuditLog"/>, pode não
/// ter organização (ex.: login com e-mail inexistente) e por isso não é tenant-owned: a consulta aplica as
/// regras de visibilidade explicitamente. Nunca contém senha, token, link com token ou conteúdo clínico;
/// o IP é gravado mascarado.
/// </summary>
public class SecurityEvent
{
    public const int EventTypeMaxLength = 100;
    public const int EmailMaxLength = 256;
    public const int IpAddressMaxLength = 45;
    public const int DetailsMaxLength = 500;

    private SecurityEvent()
    {
        EventType = string.Empty;
    }

    public SecurityEvent(string eventType, DateTime occurredAtUtc, Guid? userId, Guid? organizationId, string? email, string? ipAddress, string? details)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(eventType);
        Id = Guid.CreateVersion7();
        EventType = eventType;
        OccurredAtUtc = occurredAtUtc;
        UserId = userId;
        OrganizationId = organizationId;
        Email = Limit(email?.Trim().ToLowerInvariant(), EmailMaxLength);
        IpAddress = Limit(ipAddress, IpAddressMaxLength);
        Details = Limit(details, DetailsMaxLength);
    }

    public Guid Id { get; private set; }

    public string EventType { get; private set; }

    public DateTime OccurredAtUtc { get; private set; }

    /// <summary>Usuário envolvido (autor ou alvo), quando conhecido.</summary>
    public Guid? UserId { get; private set; }

    public Guid? OrganizationId { get; private set; }

    /// <summary>E-mail informado na tentativa (útil para falhas de login sem usuário identificado).</summary>
    public string? Email { get; private set; }

    public string? IpAddress { get; private set; }

    public string? Details { get; private set; }

    private static string? Limit(string? value, int max) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Length <= max ? value : value[..max];
}
