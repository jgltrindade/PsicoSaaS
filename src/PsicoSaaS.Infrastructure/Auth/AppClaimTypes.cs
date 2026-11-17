namespace PsicoSaaS.Infrastructure.Auth;

/// <summary>Nomes das claims emitidas no access token.</summary>
public static class AppClaimTypes
{
    public const string Subject = "sub";
    public const string Name = "name";
    public const string Email = "email";
    public const string OrganizationId = "org_id";
    public const string MembershipId = "mbr_id";

    /// <summary>Sessão (família de refresh tokens). Validada a cada requisição: logout e redefinição de senha a encerram.</summary>
    public const string SessionId = "sid";

    /// <summary>
    /// Papéis não são emitidos no token: são carregados do banco a cada requisição e
    /// adicionados à identidade com este tipo de claim.
    /// </summary>
    public const string Role = "role";
}
