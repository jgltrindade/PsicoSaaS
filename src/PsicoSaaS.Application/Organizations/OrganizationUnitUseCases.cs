using PsicoSaaS.Application.Abstractions;
using PsicoSaaS.Application.Authorization;
using PsicoSaaS.Domain.Entities;
using PsicoSaaS.Domain.Exceptions;

namespace PsicoSaaS.Application.Organizations;

/// <summary>
/// Casos de uso de unidades de atendimento (piloto da ADR-027): regras de permissão, unicidade do nome e
/// auditoria ficam aqui, sem dependência de EF Core; persistência e consultas vêm por interfaces.
/// </summary>
public sealed class OrganizationUnitUseCases(
    IOrganizationUnitRepository units,
    IOrganizationUnitQueries queries,
    IUnitOfWork unitOfWork,
    ITenantContext tenantContext,
    IAuditLogger auditLogger) : IOrganizationUnitService
{
    private const string DuplicatedName = "Já existe uma unidade com este nome.";

    public Task<IReadOnlyList<OrganizationUnitDto>> ListAsync(bool includeInactive, CancellationToken cancellationToken) =>
        queries.ListAsync(includeInactive, cancellationToken);

    public async Task<OrganizationUnitDto> CreateAsync(SaveOrganizationUnitRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var tenant = EnsureCanManage();
        await EnsureUniqueNameAsync(request.Name, unitId: null, cancellationToken);

        var unit = new OrganizationUnit(tenant.OrganizationId, request.Name, request.Address);
        if (!request.IsActive)
        {
            unit.Update(request.Name, request.Address, isActive: false);
        }

        units.Add(unit);
        auditLogger.Record("organization.unit-created", nameof(OrganizationUnit), unit.Id.ToString());
        await SaveAsync(cancellationToken);
        return ToDto(unit);
    }

    public async Task<OrganizationUnitDto> UpdateAsync(Guid id, SaveOrganizationUnitRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        EnsureCanManage();
        var unit = await units.FindAsync(id, cancellationToken)
            ?? throw new NotFoundException("Unidade não encontrada.");
        await EnsureUniqueNameAsync(request.Name, id, cancellationToken);

        unit.Update(request.Name, request.Address, request.IsActive);
        auditLogger.Record("organization.unit-updated", nameof(OrganizationUnit), unit.Id.ToString(), new { unit.IsActive });
        await SaveAsync(cancellationToken);
        return ToDto(unit);
    }

    private TenantInfo EnsureCanManage()
    {
        var tenant = tenantContext.Required;
        return AccessRules.CanManageOrganizationSettings(tenant)
            ? tenant
            : throw new ForbiddenAccessException("Seu papel não permite gerenciar unidades.");
    }

    /// <summary>Duas gravações simultâneas com o mesmo nome: o índice único decide e a regra responde igual.</summary>
    private async Task SaveAsync(CancellationToken cancellationToken)
    {
        try
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }
        catch (UniqueConstraintViolationException ex) when (ex.ConstraintName == UniqueConstraints.UnitNamePerOrganization)
        {
            throw new BusinessRuleException("unit.duplicated", DuplicatedName);
        }
    }

    private async Task EnsureUniqueNameAsync(string name, Guid? unitId, CancellationToken cancellationToken)
    {
        if (await units.NameExistsAsync(name.Trim(), unitId, cancellationToken))
        {
            throw new BusinessRuleException("unit.duplicated", DuplicatedName);
        }
    }

    private static OrganizationUnitDto ToDto(OrganizationUnit unit) => new(unit.Id, unit.Name, unit.Address, unit.IsActive);
}
