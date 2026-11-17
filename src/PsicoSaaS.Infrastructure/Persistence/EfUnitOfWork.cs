using Microsoft.EntityFrameworkCore;
using PsicoSaaS.Application.Abstractions;

namespace PsicoSaaS.Infrastructure.Persistence;

/// <summary>
/// Unidade de trabalho sobre o <see cref="AppDbContext"/> da requisição (valida o isolamento entre organizações ao
/// gravar). Traduz erros do EF/MySQL para exceções de Application, para que os casos de uso não dependam do EF.
/// </summary>
public sealed class EfUnitOfWork(AppDbContext db) : IUnitOfWork
{
    public async Task SaveChangesAsync(CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException ex)
        {
            throw new ConcurrencyConflictException("Os dados foram alterados por outra operação. Recarregue e tente novamente.", ex);
        }
        catch (DbUpdateException ex) when (DbErrors.TryGetUniqueViolation(ex, out var constraint))
        {
            throw new UniqueConstraintViolationException(constraint, ex);
        }
    }
}
