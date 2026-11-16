using Microsoft.EntityFrameworkCore;
using PsicoSaaS.Application.Abstractions;
using PsicoSaaS.Domain.Enums;
using PsicoSaaS.Infrastructure.Persistence;

namespace PsicoSaaS.Infrastructure.Tenancy;

/// <summary>
/// Valida, a cada requisição autenticada, que a associação indicada no token ainda existe,
/// está ativa e pertence ao usuário e à organização do token. Os papéis vêm do banco, não do
/// token, para que mudanças de permissão tenham efeito imediato.
/// </summary>
public sealed class TenantResolver(AppDbContext db)
{
    public async Task<TenantInfo?> ResolveAsync(Guid userId, Guid organizationId, Guid membershipId, CancellationToken cancellationToken)
    {
        // IgnoreQueryFilters é necessário porque ainda não há tenant ativo; a consulta é
        // restringida explicitamente por usuário, organização e associação.
        var membership = await db.OrganizationMemberships
            .IgnoreQueryFilters([AppDbContext.TenantFilter])
            .AsNoTracking()
            .Where(m => m.Id == membershipId
                && m.UserId == userId
                && m.OrganizationId == organizationId
                && m.IsActive
                && m.Organization!.IsActive)
            .Select(m => new
            {
                m.Id,
                Roles = m.Roles.Where(r => r.OrganizationId == organizationId).Select(r => r.Role).ToList(),
            })
            .SingleOrDefaultAsync(cancellationToken);

        if (membership is null || membership.Roles.Count == 0)
        {
            return null;
        }

        return new TenantInfo(organizationId, userId, membership.Id, new HashSet<OrganizationRole>(membership.Roles));
    }
}
