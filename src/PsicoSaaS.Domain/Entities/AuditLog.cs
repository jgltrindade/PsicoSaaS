using PsicoSaaS.Domain.Common;

namespace PsicoSaaS.Domain.Entities;

/// <summary>
/// Trilha de auditoria de metadados. Nunca armazenar conteúdo clínico, senhas ou tokens.
/// </summary>
public class AuditLog : ITenantOwned
{
    public const int ActionMaxLength = 100;
    public const int EntityNameMaxLength = 100;
    public const int EntityIdMaxLength = 64;

    private AuditLog()
    {
        Action = string.Empty;
        EntityName = string.Empty;
    }

    public AuditLog(
        Guid organizationId,
        Guid? actorUserId,
        string action,
        string entityName,
        string? entityId,
        DateTime occurredAtUtc,
        string? metadataJson = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(action);
        ArgumentException.ThrowIfNullOrWhiteSpace(entityName);

        Id = Guid.CreateVersion7();
        OrganizationId = organizationId;
        ActorUserId = actorUserId;
        Action = action;
        EntityName = entityName;
        EntityId = entityId;
        OccurredAtUtc = occurredAtUtc;
        MetadataJson = metadataJson;
    }

    public Guid Id { get; private set; }

    public Guid OrganizationId { get; private set; }

    public Guid? ActorUserId { get; private set; }

    public string Action { get; private set; }

    public string EntityName { get; private set; }

    public string? EntityId { get; private set; }

    public DateTime OccurredAtUtc { get; private set; }

    public string? MetadataJson { get; private set; }
}
