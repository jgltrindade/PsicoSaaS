using Microsoft.EntityFrameworkCore;
using PsicoSaaS.Application.Abstractions;
using PsicoSaaS.Application.Authorization;
using PsicoSaaS.Application.Organizations;
using PsicoSaaS.Domain.Entities;
using PsicoSaaS.Domain.Exceptions;
using PsicoSaaS.Infrastructure.Persistence;

namespace PsicoSaaS.Infrastructure.Organizations;

public sealed class OrganizationUnitService(AppDbContext db, ITenantContext tenantContext, IAuditLogger auditLogger) : IOrganizationUnitService
{
    public async Task<IReadOnlyList<OrganizationUnitDto>> ListAsync(bool includeInactive, CancellationToken cancellationToken) =>
        await db.OrganizationUnits
            .Where(u => includeInactive || u.IsActive)
            .OrderBy(u => u.Name)
            .Select(u => new OrganizationUnitDto(u.Id, u.Name, u.Address, u.IsActive))
            .ToListAsync(cancellationToken);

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

        db.OrganizationUnits.Add(unit);
        auditLogger.Record("organization.unit-created", nameof(OrganizationUnit), unit.Id.ToString());
        await db.SaveChangesAsync(cancellationToken);
        return ToDto(unit);
    }

    public async Task<OrganizationUnitDto> UpdateAsync(Guid id, SaveOrganizationUnitRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        EnsureCanManage();
        var unit = await db.OrganizationUnits.SingleOrDefaultAsync(u => u.Id == id, cancellationToken)
            ?? throw new NotFoundException("Unidade não encontrada.");
        await EnsureUniqueNameAsync(request.Name, id, cancellationToken);

        unit.Update(request.Name, request.Address, request.IsActive);
        auditLogger.Record("organization.unit-updated", nameof(OrganizationUnit), unit.Id.ToString(), new { unit.IsActive });
        await db.SaveChangesAsync(cancellationToken);
        return ToDto(unit);
    }

    private TenantInfo EnsureCanManage()
    {
        var tenant = tenantContext.Required;
        return AccessRules.CanManageOrganizationSettings(tenant)
            ? tenant
            : throw new ForbiddenAccessException("Seu papel não permite gerenciar unidades.");
    }

    private async Task EnsureUniqueNameAsync(string name, Guid? unitId, CancellationToken cancellationToken)
    {
        var trimmed = name.Trim();
        if (await db.OrganizationUnits.AnyAsync(u => u.Name == trimmed && u.Id != unitId, cancellationToken))
        {
            throw new BusinessRuleException("unit.duplicated", "Já existe uma unidade com este nome.");
        }
    }

    private static OrganizationUnitDto ToDto(OrganizationUnit unit) => new(unit.Id, unit.Name, unit.Address, unit.IsActive);
}
