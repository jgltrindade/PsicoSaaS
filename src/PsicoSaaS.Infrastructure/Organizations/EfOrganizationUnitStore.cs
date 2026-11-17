using Microsoft.EntityFrameworkCore;
using PsicoSaaS.Application.Organizations;
using PsicoSaaS.Domain.Entities;
using PsicoSaaS.Infrastructure.Persistence;

namespace PsicoSaaS.Infrastructure.Organizations;

/// <summary>
/// Persistência de unidades com EF Core. O filtro global de tenant restringe tudo à organização ativa,
/// então unidade de outra organização simplesmente não é encontrada.
/// </summary>
public sealed class EfOrganizationUnitStore(AppDbContext db) : IOrganizationUnitRepository, IOrganizationUnitQueries
{
    public Task<OrganizationUnit?> FindAsync(Guid id, CancellationToken cancellationToken) =>
        db.OrganizationUnits.SingleOrDefaultAsync(u => u.Id == id, cancellationToken);

    public Task<bool> NameExistsAsync(string name, Guid? exceptUnitId, CancellationToken cancellationToken) =>
        db.OrganizationUnits.AnyAsync(u => u.Name == name && u.Id != exceptUnitId, cancellationToken);

    public void Add(OrganizationUnit unit) => db.OrganizationUnits.Add(unit);

    public async Task<IReadOnlyList<OrganizationUnitDto>> ListAsync(bool includeInactive, CancellationToken cancellationToken) =>
        await db.OrganizationUnits
            .AsNoTracking()
            .Where(u => includeInactive || u.IsActive)
            .OrderBy(u => u.Name)
            .Select(u => new OrganizationUnitDto(u.Id, u.Name, u.Address, u.IsActive))
            .ToListAsync(cancellationToken);
}
