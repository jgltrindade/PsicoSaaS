namespace PsicoSaaS.Application.Auth;

public interface IAuthService
{
    Task<AuthResult> RegisterOrganizationAsync(RegisterOrganizationRequest request, CancellationToken cancellationToken);

    Task<AuthResult> LoginAsync(LoginRequest request, CancellationToken cancellationToken);

    /// <summary>Valida e rotaciona o refresh token. Reuso de token já rotacionado revoga a família inteira.</summary>
    Task<AuthResult> RefreshAsync(string refreshToken, CancellationToken cancellationToken);

    Task LogoutAsync(string? refreshToken, CancellationToken cancellationToken);

    /// <summary>Troca a organização ativa do usuário atual, após validar a associação.</summary>
    Task<AuthResult> SwitchOrganizationAsync(Guid organizationId, string? currentRefreshToken, CancellationToken cancellationToken);

    Task<SessionResponse> GetSessionAsync(CancellationToken cancellationToken);

    Task<IReadOnlyList<OrganizationSummaryDto>> GetOrganizationsAsync(CancellationToken cancellationToken);
}
