using PsicoSaaS.Application.Abstractions;
using PsicoSaaS.Domain.Enums;

namespace PsicoSaaS.Tests.Unit.UseCases;

/// <summary>Portas transversais em memória para testar casos de uso sem banco (ADR-027).</summary>
internal sealed class FakeTenant(Guid organizationId, Guid userId, params OrganizationRole[] roles) : ITenantContext
{
    public TenantInfo? Current => Required;

    public TenantInfo Required { get; } = new(organizationId, userId, Guid.NewGuid(), roles.ToHashSet());
}

internal sealed class FakeAudit : IAuditLogger
{
    public List<string> Actions { get; } = [];

    public void Record(string action, string entityName, string? entityId, object? metadata = null) => Actions.Add(action);
}

/// <summary>Conta as gravações e pode simular erros de persistência traduzidos (unicidade, concorrência).</summary>
internal sealed class FakeUnitOfWork : IUnitOfWork
{
    public int Saves { get; private set; }

    public Exception? FailWith { get; set; }

    public Task SaveChangesAsync(CancellationToken cancellationToken)
    {
        if (FailWith is { } failure)
        {
            throw failure;
        }

        Saves++;
        return Task.CompletedTask;
    }
}

/// <summary>Relógio fixo: "hoje" em São Paulo é a data local deste instante.</summary>
internal sealed class FixedClock(DateTimeOffset now) : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => now;
}
