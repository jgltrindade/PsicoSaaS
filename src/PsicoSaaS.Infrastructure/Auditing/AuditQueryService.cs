using Microsoft.EntityFrameworkCore;
using PsicoSaaS.Application.Abstractions;
using PsicoSaaS.Application.Auditing;
using PsicoSaaS.Application.Authorization;
using PsicoSaaS.Application.Common;
using PsicoSaaS.Domain.Enums;
using PsicoSaaS.Domain.Exceptions;
using PsicoSaaS.Infrastructure.Persistence;

namespace PsicoSaaS.Infrastructure.Auditing;

/// <summary>
/// Junta <c>AuditLogs</c> (operações) e <c>SecurityEvents</c> (segurança) numa trilha única.
/// A leitura ignora o filtro de tenant de propósito, mas sempre restrita às organizações em que o
/// usuário autenticado é Owner/ClinicAdmin ativo — calculadas aqui, nunca vindas do cliente.
/// </summary>
public sealed class AuditQueryService(AppDbContext db, ITenantContext tenantContext, TimeProvider timeProvider) : IAuditQueryService
{
    private const int DefaultDays = 30;
    private const int MaxRangeDays = 366;

    public async Task<PagedResult<AuditEventDto>> ListAsync(AuditEventQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var administered = await AdministeredOrganizationsAsync(cancellationToken);
        var organizationIds = ResolveOrganizations(administered, query.OrganizationId);
        var memberIds = await MemberIdsAsync(organizationIds, cancellationToken);

        var today = BusinessCalendar.Today(timeProvider);
        var to = query.To ?? today;
        var from = query.From ?? to.AddDays(-DefaultDays);
        if (to < from || to.DayNumber - from.DayNumber > MaxRangeDays)
        {
            throw new BusinessRuleException("audit.range", "Informe um período válido de até um ano.");
        }

        var fromUtc = BusinessCalendar.StartOfDay(from).UtcDateTime;
        var toUtc = BusinessCalendar.StartOfDay(to.AddDays(1)).UtcDateTime;
        var (page, pageSize) = Paging.Normalize(query.Page, query.PageSize);
        var take = page * pageSize;

        var includeOperations = query.Category is null or AuditCategories.Operation
            && (query.EventType is null || !SecurityEventTypes.All.Contains(query.EventType));
        var includeSecurity = query.Category is null or AuditCategories.Security
            && (query.EventType is null || SecurityEventTypes.All.Contains(query.EventType));

        var operations = db.AuditLogs.IgnoreQueryFilters([AppDbContext.TenantFilter]).AsNoTracking()
            .Where(a => organizationIds.Contains(a.OrganizationId) && a.OccurredAtUtc >= fromUtc && a.OccurredAtUtc < toUtc);
        var security = db.SecurityEvents.AsNoTracking()
            .Where(e => e.OccurredAtUtc >= fromUtc && e.OccurredAtUtc < toUtc)
            .Where(e => (e.OrganizationId != null && organizationIds.Contains(e.OrganizationId.Value))
                || (e.OrganizationId == null && e.UserId != null && memberIds.Contains(e.UserId.Value)));

        if (query.UserId is { } userId)
        {
            operations = operations.Where(a => a.ActorUserId == userId);
            security = security.Where(e => e.UserId == userId);
        }

        if (!string.IsNullOrWhiteSpace(query.EventType))
        {
            operations = operations.Where(a => a.Action == query.EventType);
            security = security.Where(e => e.EventType == query.EventType);
        }

        var operationTotal = includeOperations ? await operations.CountAsync(cancellationToken) : 0;
        var securityTotal = includeSecurity ? await security.CountAsync(cancellationToken) : 0;

        var operationRows = includeOperations
            ? await operations.OrderByDescending(a => a.OccurredAtUtc).Take(take).ToListAsync(cancellationToken)
            : [];
        var securityRows = includeSecurity
            ? await security.OrderByDescending(e => e.OccurredAtUtc).Take(take).ToListAsync(cancellationToken)
            : [];

        var names = administered.ToDictionary(o => o.Id, o => o.Name);
        var merged = operationRows
            .Select(a => new AuditEventDto(a.Id, a.OccurredAtUtc, AuditCategories.Operation, a.Action, a.ActorUserId, null, null,
                a.OrganizationId, names.GetValueOrDefault(a.OrganizationId), a.EntityName, a.EntityId, null, a.MetadataJson))
            .Concat(securityRows.Select(e => new AuditEventDto(e.Id, e.OccurredAtUtc, AuditCategories.Security, e.EventType, e.UserId, null, e.Email,
                e.OrganizationId, e.OrganizationId is { } id ? names.GetValueOrDefault(id) : null, null, null, e.IpAddress, e.Details)))
            .OrderByDescending(e => e.OccurredAtUtc)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToList();

        var userIds = merged.Where(e => e.UserId is not null).Select(e => e.UserId!.Value).Distinct().ToList();
        var userNames = await db.Users.Where(u => userIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName, cancellationToken);
        var items = merged
            .Select(e => e.UserId is { } id ? e with { UserName = userNames.GetValueOrDefault(id) } : e)
            .ToList();

        return new PagedResult<AuditEventDto>(items, page, pageSize, operationTotal + securityTotal);
    }

    public async Task<AuditFiltersDto> GetFiltersAsync(CancellationToken cancellationToken)
    {
        var administered = await AdministeredOrganizationsAsync(cancellationToken);
        var organizationIds = administered.Select(o => o.Id).ToList();
        var memberIds = await MemberIdsAsync(organizationIds, cancellationToken);

        var users = await db.Users
            .Where(u => memberIds.Contains(u.Id))
            .OrderBy(u => u.FullName)
            .Select(u => new AuditOptionDto(u.Id, u.FullName, u.Email))
            .ToListAsync(cancellationToken);
        var operationTypes = await db.AuditLogs.IgnoreQueryFilters([AppDbContext.TenantFilter])
            .Where(a => organizationIds.Contains(a.OrganizationId))
            .Select(a => a.Action)
            .Distinct()
            .OrderBy(a => a)
            .ToListAsync(cancellationToken);

        return new AuditFiltersDto(administered, users, SecurityEventTypes.All, operationTypes);
    }

    /// <summary>Organizações (ativas) em que o usuário autenticado é Owner ou ClinicAdmin ativo.</summary>
    private async Task<List<AuditOptionDto>> AdministeredOrganizationsAsync(CancellationToken cancellationToken)
    {
        var tenant = tenantContext.Required;
        if (!AccessRules.CanManageOrganizationSettings(tenant))
        {
            throw new ForbiddenAccessException("Somente proprietário(a) ou administração consultam a auditoria.");
        }

        var userId = tenant.UserId;
        return await db.OrganizationMemberships
            .IgnoreQueryFilters([AppDbContext.TenantFilter])
            .Where(m => m.UserId == userId && m.IsActive && m.Organization!.IsActive
                && m.Roles.Any(r => r.Role == OrganizationRole.Owner || r.Role == OrganizationRole.ClinicAdmin))
            .OrderBy(m => m.Organization!.Name)
            .Select(m => new AuditOptionDto(m.OrganizationId, m.Organization!.Name, null))
            .ToListAsync(cancellationToken);
    }

    private static List<Guid> ResolveOrganizations(List<AuditOptionDto> administered, Guid? requested)
    {
        if (requested is null)
        {
            return administered.Select(o => o.Id).ToList();
        }

        return administered.Any(o => o.Id == requested)
            ? [requested.Value]
            : throw new ForbiddenAccessException("Você não administra esta organização.");
    }

    /// <summary>Membros (atuais ou antigos) das organizações: donos dos eventos sem organização visíveis.</summary>
    private async Task<List<Guid>> MemberIdsAsync(List<Guid> organizationIds, CancellationToken cancellationToken) =>
        await db.OrganizationMemberships
            .IgnoreQueryFilters([AppDbContext.TenantFilter])
            .Where(m => organizationIds.Contains(m.OrganizationId))
            .Select(m => m.UserId)
            .Distinct()
            .ToListAsync(cancellationToken);
}
