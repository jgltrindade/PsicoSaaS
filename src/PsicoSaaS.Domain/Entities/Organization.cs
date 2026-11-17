using PsicoSaaS.Domain.Enums;

namespace PsicoSaaS.Domain.Entities;

/// <summary>Tenant. Um consultório individual também é uma organização.</summary>
public class Organization
{
    public const int NameMaxLength = 200;
    public const int PaymentInstructionsMaxLength = 300;

    private Organization()
    {
        Name = string.Empty;
    }

    public Organization(string name, OrganizationType type, DateTime createdAtUtc)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        Id = Guid.CreateVersion7();
        Name = name.Trim();
        Type = type;
        CreatedAtUtc = createdAtUtc;
        IsActive = true;
    }

    public Guid Id { get; private set; }

    public string Name { get; private set; }

    public OrganizationType Type { get; private set; }

    public DateTime CreatedAtUtc { get; private set; }

    public bool IsActive { get; private set; }

    /// <summary>
    /// Instruções de pagamento incluídas nas mensagens de cobrança (ex.: chave PIX ou link de pagamento).
    /// Texto administrativo definido pela organização.
    /// </summary>
    public string? PaymentInstructions { get; private set; }

    public void Rename(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        Name = name.Trim();
    }

    public void UpdateSettings(string name, string? paymentInstructions)
    {
        Rename(name);
        PaymentInstructions = string.IsNullOrWhiteSpace(paymentInstructions) ? null : paymentInstructions.Trim();
    }

    public void Deactivate() => IsActive = false;
}
