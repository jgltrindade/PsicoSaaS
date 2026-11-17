using System.ComponentModel.DataAnnotations;
using PsicoSaaS.Domain.Entities;

namespace PsicoSaaS.Application.Organizations;

public sealed record OrganizationUnitDto(Guid Id, string Name, string? Address, bool IsActive);

public sealed class SaveOrganizationUnitRequest
{
    [Required(ErrorMessage = "Informe o nome da unidade.")]
    [StringLength(OrganizationUnit.NameMaxLength, MinimumLength = 2, ErrorMessage = "O nome deve ter entre {2} e {1} caracteres.")]
    public string Name { get; init; } = string.Empty;

    [StringLength(OrganizationUnit.AddressMaxLength, ErrorMessage = "O endereço deve ter no máximo {1} caracteres.")]
    public string? Address { get; init; }

    public bool IsActive { get; init; } = true;
}

/// <summary>Unidades de atendimento: leitura por qualquer membro; gestão por Owner/ClinicAdmin.</summary>
public interface IOrganizationUnitService
{
    Task<IReadOnlyList<OrganizationUnitDto>> ListAsync(bool includeInactive, CancellationToken cancellationToken);

    Task<OrganizationUnitDto> CreateAsync(SaveOrganizationUnitRequest request, CancellationToken cancellationToken);

    Task<OrganizationUnitDto> UpdateAsync(Guid id, SaveOrganizationUnitRequest request, CancellationToken cancellationToken);
}
