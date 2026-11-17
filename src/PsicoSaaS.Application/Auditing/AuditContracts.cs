using PsicoSaaS.Application.Common;

namespace PsicoSaaS.Application.Auditing;

public static class AuditCategories
{
    /// <summary>Autenticação, sessões e acessos negados (<c>SecurityEvents</c>).</summary>
    public const string Security = "security";

    /// <summary>Operações registradas pelos módulos (<c>AuditLogs</c>): equipe, pacientes, agenda, financeiro…</summary>
    public const string Operation = "operation";
}

/// <summary>Filtros da consulta. Datas no calendário de São Paulo; padrão: últimos 30 dias.</summary>
public sealed class AuditEventQuery
{
    public DateOnly? From { get; init; }

    public DateOnly? To { get; init; }

    public Guid? UserId { get; init; }

    public Guid? OrganizationId { get; init; }

    public string? EventType { get; init; }

    /// <summary><see cref="AuditCategories.Security"/> ou <see cref="AuditCategories.Operation"/>.</summary>
    public string? Category { get; init; }

    public int? Page { get; init; }

    public int? PageSize { get; init; }
}

/// <summary>Evento exibido na trilha. Nunca contém senha, token ou conteúdo clínico.</summary>
public sealed record AuditEventDto(
    Guid Id,
    DateTime OccurredAtUtc,
    string Category,
    string EventType,
    Guid? UserId,
    string? UserName,
    string? Email,
    Guid? OrganizationId,
    string? OrganizationName,
    string? EntityName,
    string? EntityId,
    string? IpAddress,
    string? Details);

public sealed record AuditOptionDto(Guid Id, string Name, string? Email = null);

public sealed record AuditFiltersDto(
    IReadOnlyList<AuditOptionDto> Organizations,
    IReadOnlyList<AuditOptionDto> Users,
    IReadOnlyList<string> SecurityEventTypes,
    IReadOnlyList<string> OperationEventTypes);

/// <summary>
/// Consulta da auditoria para Owner/ClinicAdmin, restrita às organizações que a pessoa administra.
/// Eventos de segurança sem organização (ex.: falha de login) aparecem para os administradores das
/// organizações das quais o usuário do evento é membro; tentativas com e-mail inexistente não aparecem.
/// </summary>
public interface IAuditQueryService
{
    Task<PagedResult<AuditEventDto>> ListAsync(AuditEventQuery query, CancellationToken cancellationToken);

    Task<AuditFiltersDto> GetFiltersAsync(CancellationToken cancellationToken);
}
