namespace PsicoSaaS.Application.Auth;

public interface IAuthService
{
    Task<AuthResult> RegisterOrganizationAsync(RegisterOrganizationRequest request, CancellationToken cancellationToken);

    /// <summary>Falhas (e-mail inexistente, senha errada, origem ou conta bloqueada) têm a mesma resposta e o mesmo custo.</summary>
    Task<AuthResult> LoginAsync(LoginRequest request, string? clientAddress, CancellationToken cancellationToken);

    /// <summary>
    /// Valida e rotaciona o refresh token de forma atômica (só uma renovação simultânea vence).
    /// Reuso de token já rotacionado revoga a família inteira, salvo dentro da janela de concorrência.
    /// </summary>
    Task<AuthResult> RefreshAsync(string refreshToken, CancellationToken cancellationToken);

    Task LogoutAsync(string? refreshToken, CancellationToken cancellationToken);

    /// <summary>Troca a organização ativa do usuário atual, após validar a associação.</summary>
    Task<AuthResult> SwitchOrganizationAsync(Guid organizationId, string? currentRefreshToken, CancellationToken cancellationToken);

    Task<SessionResponse> GetSessionAsync(CancellationToken cancellationToken);

    Task<IReadOnlyList<OrganizationSummaryDto>> GetOrganizationsAsync(CancellationToken cancellationToken);

    /// <summary>Sessões ativas do usuário autenticado (todas as organizações), marcando a atual.</summary>
    Task<IReadOnlyList<SessionDto>> ListSessionsAsync(CancellationToken cancellationToken);

    /// <summary>Encerra uma sessão do próprio usuário. Retorna true se era a sessão atual.</summary>
    Task<bool> RevokeSessionAsync(Guid sessionId, CancellationToken cancellationToken);

    /// <summary>Encerra todas as sessões do usuário, exceto a atual. Retorna quantas foram encerradas.</summary>
    Task<int> RevokeOtherSessionsAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Troca a senha (exige a atual, com limite de tentativas), encerra <b>todas</b> as sessões e inicia uma
    /// sessão nova neste aparelho.
    /// </summary>
    Task<AuthResult> ChangePasswordAsync(ChangePasswordRequest request, CancellationToken cancellationToken);
}
