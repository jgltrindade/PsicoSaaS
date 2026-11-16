using System.Text.Json;
using PsicoSaaS.Application.Abstractions;
using PsicoSaaS.Domain.Entities;
using PsicoSaaS.Infrastructure.Persistence;

namespace PsicoSaaS.Infrastructure.Auditing;

public sealed class AuditLogger(AppDbContext db, ITenantContext tenantContext, TimeProvider timeProvider) : IAuditLogger
{
    public void Record(string action, string entityName, string? entityId, object? metadata = null)
    {
        var tenant = tenantContext.Required;
        var metadataJson = metadata is null ? null : JsonSerializer.Serialize(metadata);

        db.AuditLogs.Add(new AuditLog(
            tenant.OrganizationId,
            tenant.UserId,
            action,
            entityName,
            entityId,
            timeProvider.GetUtcNow().UtcDateTime,
            metadataJson));
    }
}
