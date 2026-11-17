using Microsoft.EntityFrameworkCore;
using PsicoSaaS.Application.Abstractions;
using PsicoSaaS.Infrastructure.Persistence;

namespace PsicoSaaS.Infrastructure.LocalData;

/// <summary>Contagens da verificação (nunca conteúdo).</summary>
public sealed record ProtectedDataReport(
    int Records,
    int RecordsUnreadable,
    int Addenda,
    int AddendaUnreadable,
    int AudioFiles,
    int AudioMissing,
    int AudioUnreadable)
{
    public bool IsHealthy => RecordsUnreadable == 0 && AddendaUnreadable == 0 && AudioMissing == 0 && AudioUnreadable == 0;
}

/// <summary>
/// Confere se todo o conteúdo protegido pode ser aberto com o key ring e os arquivos atuais —
/// usado após restaurar um backup, trocar de máquina/usuário ou mover as pastas de dados.
/// Lê <b>todas</b> as organizações (ignora o filtro de tenant): é uma ferramenta de manutenção
/// executada pela linha de comando (<c>--verify-protected-data</c>), sem endpoint HTTP. O conteúdo
/// aberto é descartado imediatamente; só contagens são retornadas.
/// </summary>
public sealed class ProtectedDataVerifier(AppDbContext db, IClinicalDataProtector protector, IAudioStorage audioStorage)
{
    public async Task<ProtectedDataReport> VerifyAsync(CancellationToken cancellationToken)
    {
        var records = await db.ClinicalRecords
            .IgnoreQueryFilters([AppDbContext.TenantFilter])
            .AsNoTracking()
            .Select(r => r.ContentProtected)
            .ToListAsync(cancellationToken);

        var addenda = await db.ClinicalRecordAddenda
            .IgnoreQueryFilters([AppDbContext.TenantFilter])
            .AsNoTracking()
            .Select(a => new { a.ContentProtected, a.ReasonProtected })
            .ToListAsync(cancellationToken);

        var audioKeys = await db.AudioRecordings
            .IgnoreQueryFilters([AppDbContext.TenantFilter])
            .AsNoTracking()
            .Where(a => a.DeletedAtUtc == null)
            .Select(a => a.StorageKey)
            .ToListAsync(cancellationToken);

        var recordsUnreadable = records.Count(value => !CanOpen(value));
        var addendaUnreadable = addenda.Count(a => !CanOpen(a.ContentProtected) || !CanOpen(a.ReasonProtected));

        int audioMissing = 0, audioUnreadable = 0;
        foreach (var key in audioKeys)
        {
            try
            {
                _ = await audioStorage.ReadAsync(key, cancellationToken);
            }
            catch (FileNotFoundException)
            {
                audioMissing++;
            }
            catch (ProtectedContentUnreadableException)
            {
                audioUnreadable++;
            }
        }

        return new ProtectedDataReport(records.Count, recordsUnreadable, addenda.Count, addendaUnreadable, audioKeys.Count, audioMissing, audioUnreadable);
    }

    private bool CanOpen(string protectedValue)
    {
        try
        {
            _ = protector.UnprotectText(protectedValue);
            return true;
        }
        catch (ProtectedContentUnreadableException)
        {
            return false;
        }
    }
}
