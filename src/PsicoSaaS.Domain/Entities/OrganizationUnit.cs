using PsicoSaaS.Domain.Common;

namespace PsicoSaaS.Domain.Entities;

/// <summary>Unidade/endereço de atendimento de uma clínica (opcional nas consultas).</summary>
public class OrganizationUnit : ITenantOwned
{
    public const int NameMaxLength = 150;
    public const int AddressMaxLength = 300;

    private OrganizationUnit()
    {
        Name = string.Empty;
    }

    public OrganizationUnit(Guid organizationId, string name, string? address)
    {
        Id = Guid.CreateVersion7();
        OrganizationId = organizationId;
        Name = string.Empty;
        IsActive = true;
        Update(name, address, isActive: true);
    }

    public Guid Id { get; private set; }

    public Guid OrganizationId { get; private set; }

    public string Name { get; private set; }

    public string? Address { get; private set; }

    /// <summary>Unidades inativas não recebem novas consultas, mas permanecem no histórico.</summary>
    public bool IsActive { get; private set; }

    public void Update(string name, string? address, bool isActive)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        Name = name.Trim();
        Address = string.IsNullOrWhiteSpace(address) ? null : address.Trim();
        IsActive = isActive;
    }
}
