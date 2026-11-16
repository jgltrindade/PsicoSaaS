using PsicoSaaS.Domain.Enums;

namespace PsicoSaaS.Domain.Entities;

/// <summary>Tenant. Um consultório individual também é uma organização.</summary>
public class Organization
{
    public const int NameMaxLength = 200;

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

    public void Rename(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        Name = name.Trim();
    }

    public void Deactivate() => IsActive = false;
}
