using PsicoSaaS.Application.Abstractions;
using PsicoSaaS.Domain.Exceptions;

namespace PsicoSaaS.Infrastructure.Tenancy;

/// <summary>
/// Implementação scoped de <see cref="ITenantContext"/>. Preenchida somente pelo backend:
/// após validar o JWT e a associação no banco (<see cref="TenantResolver"/>), ou em fluxos
/// internos explícitos (cadastro de organização, seed de desenvolvimento).
/// </summary>
public sealed class TenantContext : ITenantContext
{
    public TenantInfo? Current { get; private set; }

    public TenantInfo Required =>
        Current ?? throw new TenantIsolationException("Nenhuma organização ativa para esta operação.");

    public void Set(TenantInfo tenant)
    {
        ArgumentNullException.ThrowIfNull(tenant);
        Current = tenant;
    }

    public void Clear() => Current = null;
}
