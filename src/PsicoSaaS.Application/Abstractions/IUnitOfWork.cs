namespace PsicoSaaS.Application.Abstractions;

/// <summary>
/// Confirma de uma vez as alterações feitas pelos repositórios na requisição atual, junto com os registros de
/// auditoria pendentes (<see cref="IAuditLogger"/>). Casos de uso chamam no máximo uma vez por operação.
/// A implementação (EF Core) mantém as garantias de isolamento entre organizações na gravação.
/// </summary>
public interface IUnitOfWork
{
    Task SaveChangesAsync(CancellationToken cancellationToken);
}
