namespace PsicoSaaS.Application.Abstractions;

/// <summary>
/// Registra metadados de auditoria na organização ativa. O registro é persistido junto com
/// o próximo SaveChanges da requisição. Nunca passe conteúdo clínico, senhas ou tokens em
/// <paramref name="metadata"/>.
/// </summary>
public interface IAuditLogger
{
    void Record(string action, string entityName, string? entityId, object? metadata = null);
}
