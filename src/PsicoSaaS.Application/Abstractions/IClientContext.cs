namespace PsicoSaaS.Application.Abstractions;

/// <summary>Dados do cliente da requisição atual (origem, navegador e sessão do access token).</summary>
public interface IClientContext
{
    /// <summary>IP de origem como recebido (use a versão mascarada para gravar).</summary>
    string? IpAddress { get; }

    string? UserAgent { get; }

    /// <summary>Sessão (claim <c>sid</c>) do access token, quando autenticado.</summary>
    Guid? SessionId { get; }
}
