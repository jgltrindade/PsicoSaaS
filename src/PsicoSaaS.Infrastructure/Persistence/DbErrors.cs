using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using MySql.Data.MySqlClient;

namespace PsicoSaaS.Infrastructure.Persistence;

internal static partial class DbErrors
{
    /// <summary>Violação de índice único no MySQL (ER_DUP_ENTRY, 1062).</summary>
    public static bool IsUniqueViolation(DbUpdateException exception, string indexName) =>
        TryGetUniqueViolation(exception, out var violated) && string.Equals(violated, indexName, StringComparison.OrdinalIgnoreCase);

    /// <summary>Nome do índice violado ("Duplicate entry '…' for key 'Tabela.Indice'").</summary>
    public static bool TryGetUniqueViolation(DbUpdateException exception, out string indexName)
    {
        indexName = string.Empty;
        if (exception.InnerException is not MySqlException { Number: 1062 } mysql)
        {
            return false;
        }

        var match = DuplicateKeyPattern().Match(mysql.Message);
        indexName = match.Success ? match.Groups["key"].Value.Split('.')[^1] : string.Empty;
        return true;
    }

    [GeneratedRegex("for key '(?<key>[^']+)'")]
    private static partial Regex DuplicateKeyPattern();
}
