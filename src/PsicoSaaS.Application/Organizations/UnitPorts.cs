using PsicoSaaS.Domain.Entities;

namespace PsicoSaaS.Application.Organizations;

/// <summary>
/// Escrita de unidades da organização ativa. Implementações devem restringir tudo à organização do tenant
/// atual (unidade de outra organização = inexistente).
/// </summary>
public interface IOrganizationUnitRepository
{
    Task<OrganizationUnit?> FindAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>Nome já usado por outra unidade da organização (comparação sem diferenciar maiúsculas/acentos do banco).</summary>
    Task<bool> NameExistsAsync(string name, Guid? exceptUnitId, CancellationToken cancellationToken);

    void Add(OrganizationUnit unit);
}

/// <summary>Leituras de unidades devolvidas já como DTO (projeção feita pela persistência).</summary>
public interface IOrganizationUnitQueries
{
    Task<IReadOnlyList<OrganizationUnitDto>> ListAsync(bool includeInactive, CancellationToken cancellationToken);
}
