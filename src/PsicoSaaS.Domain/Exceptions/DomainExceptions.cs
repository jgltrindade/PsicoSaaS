namespace PsicoSaaS.Domain.Exceptions;

/// <summary>
/// Base para exceções esperadas, convertidas em Problem Details pela API.
/// As mensagens são exibidas ao usuário (pt-BR) e nunca devem conter dados sensíveis.
/// </summary>
public abstract class DomainException : Exception
{
    protected DomainException(string message)
        : base(message)
    {
    }

    protected DomainException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

/// <summary>Recurso inexistente ou pertencente a outra organização (resposta 404).</summary>
public sealed class NotFoundException : DomainException
{
    public NotFoundException(string message = "Recurso não encontrado.")
        : base(message)
    {
    }
}

/// <summary>Usuário autenticado sem permissão para a operação (resposta 403).</summary>
public sealed class ForbiddenAccessException : DomainException
{
    public ForbiddenAccessException(string message = "Você não tem permissão para realizar esta operação.")
        : base(message)
    {
    }
}

/// <summary>Violação de regra de negócio (resposta 409/422 conforme o caso).</summary>
public sealed class BusinessRuleException : DomainException
{
    public BusinessRuleException(string code, string message)
        : base(message)
    {
        Code = code;
    }

    public string Code { get; }
}

/// <summary>
/// Tentativa de ler ou gravar dados fora da organização ativa. Tratada como 404 para não
/// revelar a existência de recursos de outro tenant.
/// </summary>
public sealed class TenantIsolationException : DomainException
{
    public TenantIsolationException(string message)
        : base(message)
    {
    }
}
